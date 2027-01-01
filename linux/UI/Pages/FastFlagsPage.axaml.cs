using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using BloxCode.Core;

namespace BloxCode.Linux.UI.Pages;

/// <summary>
/// Preset toggles. Only flags that work in the Android client Sober runs are offered here; the
/// Windows-only ones (exclusive fullscreen, DPI scaling, rendering API) stay reachable through the editor.
/// </summary>
public partial class FastFlagsPage : UserControl
{
    private readonly MainWindow _window;
    private bool _syncing;

    public FastFlagsPage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);
        BuildSegments(GraphicsSegments, "graphics", GraphicsPresetText.Options, v => FastFlagPresets.ApplyGraphicsPreset(Enum.Parse<GraphicsPreset>(v!)));
        BuildSegments(MsaaSegments, "msaa", FastFlagPresets.MsaaModes, v => FastFlagPresets.MsaaSamples = v);

        Sync();
    }

    private void BuildSegments(Panel host, string group, (string Label, string? Value)[] options, Action<string?> apply)
    {
        foreach (var (label, value) in options)
        {
            var segment = new RadioButton { Content = L.T(label), GroupName = group + GetHashCode(), Tag = value };
            segment.Theme = Res.Theme("Segment");
            segment.IsCheckedChanged += (_, _) =>
            {
                if (_syncing || segment.IsChecked != true) return;
                apply(value);
                Store.SaveSettings();
                Sync();
            };
            host.Children.Add(segment);
        }
    }

    /// <summary>Reflects the settings dictionary in the preset controls and the editor summary.</summary>
    private void Sync()
    {
        _syncing = true;
        var graphics = FastFlagPresets.CurrentGraphicsPreset;
        SelectSegment(GraphicsSegments, graphics?.ToString(), fallbackToFirst: false);
        GraphicsHint.Text = GraphicsPresetText.Describe(graphics);
        SelectSegment(MsaaSegments, FastFlagPresets.MsaaSamples);

        PauseLighting.IsChecked = FastFlagPresets.PauseLighting;
        PlainSky.IsChecked = FastFlagPresets.PlainSky;
        _syncing = false;

        if (GraphicsAdvisor.Recommended is { } recommended && GraphicsAdvisor.Gpu is { } gpu)
        {
            bool current = graphics == recommended;
            RecommendRow.Title = L.F($"For your {gpu.Describe()}, the best is {GraphicsPresetText.Name(recommended)}.");
            RecommendRow.IsVisible = !current;
            if (current)
                GraphicsHint.Text += L.F($" It's the best one for your {gpu.Describe()}.");
        }

        int custom = Store.Settings.FastFlags.Keys.Count(k => !FastFlagPresets.PresetFlags.Contains(k));
        EditorSection.Description = custom switch
        {
            0 => L.T("For those who already know Fast Flags: add your own or paste a JSON."),
            1 => L.T("You have 1 flag of your own."),
            _ => L.F($"You have {custom} flags of your own."),
        };
        RefreshProfiles();
    }

    // ===== Profiles: named copies of the whole flag set =====

    private static bool SameFlags(Dictionary<string, string> a, Dictionary<string, string> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);

    private void RefreshProfiles()
    {
        var profiles = Store.Settings.FastFlagProfiles;
        string? active = profiles.FirstOrDefault(p => SameFlags(p.Value, Store.Settings.FastFlags)).Key;
        ProfilesHint.Text = profiles.Count == 0
            ? L.T("Save the flags you have now under a name (say \"Max FPS\" or \"Pretty\") and switch between sets with one click.")
            : active is null
                ? L.T("Your current flags don't match a saved profile. Click one to switch; right-click for more.")
                : L.F($"Using {active}. Click another to switch; right-click for more.");
        using var chips = Motion.Rebuilding(ProfileChips, AutomationProperties.GetName, new Avalonia.Vector(0, -8));
        ProfileChips.Children.Clear();
        foreach (var (name, flags) in profiles.OrderBy(p => p.Key, StringComparer.CurrentCultureIgnoreCase))
            ProfileChips.Children.Add(ProfileChip(name, flags, name == active));
    }

    private RadioButton ProfileChip(string name, Dictionary<string, string> flags, bool active)
    {
        // As a text of its own: in a bare string "_" would mark a shortcut key and go away.
        var chip = new RadioButton { Content = new TextBlock { Text = name }, IsChecked = active, GroupName = "profile" + GetHashCode(), Theme = Res.Theme("Segment") };
        AutomationProperties.SetName(chip, name);
        string count = flags.Count == 1 ? L.T("1 flag") : L.F($"{flags.Count} flags");
        ToolTip.SetTip(chip, active ? L.F($"In use ({count})") : L.F($"Switch to {name} ({count})"));
        chip.Click += (_, _) => ApplyProfile(name);

        var menu = new MenuFlyout();
        void Add(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add(L.T("Use this profile"), () => ApplyProfile(name));
        Add(L.T("Update with current flags"), () => SaveProfile(name, Store.Settings.FastFlags));
        Add(L.T("Rename…"), async () =>
        {
            if (await MessageDialog.PromptAsync(_window, L.T("Rename profile"), L.T("A new name for this set of flags."), name, L.T("Rename")) is not { } renamed || renamed == name)
                return;
            if (Store.Settings.FastFlagProfiles.ContainsKey(renamed) &&
                !await MessageDialog.AskAsync(_window, L.F($"Replace {renamed}?"), L.T("Another profile already has this name; renaming replaces it."), L.T("Replace"), L.T("Cancel")))
                return;
            GameProfiles.RenameProfile(name, renamed);
            Store.SaveSettings();
            RefreshProfiles();
        });
        Add(L.T("Export to a file…"), () => ExportProfile(name, flags));
        Add(L.T("Delete"), async () =>
        {
            if (!await MessageDialog.AskAsync(_window, L.F($"Delete {name}?"), L.T("Only the saved profile goes; the flags you have now stay as they are."), L.T("Delete"), L.T("Cancel"), danger: true))
                return;
            GameProfiles.RemoveProfile(name);
            Store.SaveSettings();
            RefreshProfiles();
        });
        chip.ContextFlyout = menu;
        return chip;
    }

    private void SaveProfile(string name, Dictionary<string, string> flags)
    {
        Store.Settings.FastFlagProfiles[name] = new(flags);
        Store.SaveSettings();
        RefreshProfiles();
    }

    private async void ApplyProfile(string name)
    {
        if (!Store.Settings.FastFlagProfiles.TryGetValue(name, out var flags))
            return;
        // Unsaved flags would be lost: offer to keep them first.
        bool saved = Store.Settings.FastFlags.Count == 0 || Store.Settings.FastFlagProfiles.Values.Any(p => SameFlags(p, Store.Settings.FastFlags));
        if (!saved && !await MessageDialog.AskAsync(_window, L.F($"Switch to {name}?"),
                L.T("The flags you have now aren't saved in a profile and will be replaced. Save them first with \"Save current as…\" if you want them back later."),
                L.T("Switch"), L.T("Cancel")))
        {
            RefreshProfiles();   // The chip clicked is marked already; nothing changed.
            return;
        }
        FastFlagPresets.ReplaceAll(flags);
        Store.SaveSettings();
        Sync();
        Motion.Press(ProfileChips.Children.FirstOrDefault(c => AutomationProperties.GetName(c) == name));
    }

    private async void OnSaveProfile(object? sender, RoutedEventArgs e)
    {
        if (await MessageDialog.PromptAsync(_window, L.T("Save as a profile"), Store.Settings.FastFlags.Count == 1 ? L.T("A name for the flag you have now.") : L.F($"A name for the {Store.Settings.FastFlags.Count} flags you have now."), "", L.T("Save")) is { } name && await MayTakeAsync(name))
            SaveProfile(name, Store.Settings.FastFlags);
    }

    /// <summary>No profile has this name, or it may be replaced.</summary>
    private async Task<bool> MayTakeAsync(string name) =>
        !Store.Settings.FastFlagProfiles.ContainsKey(name)
        || await MessageDialog.AskAsync(_window, L.F($"Replace {name}?"), L.T("A profile with this name already exists."), L.T("Replace"), L.T("Cancel"));

    private async void ExportProfile(string name, Dictionary<string, string> flags)
    {
        try
        {
            string json = JsonSerializer.Serialize(flags, new JsonSerializerOptions { WriteIndented = true });
            await Files.SaveAsync(_window, L.T("Export to a file…"), string.Concat(name.Split(Path.GetInvalidFileNameChars())) + ".json", "Fast Flags", path => File.WriteAllTextAsync(path, json));
        }
        catch (Exception ex)
        {
            Logger.Warn("FastFlagsPage::Export", ex.Message);
            await MessageDialog.ShowAsync(_window, L.T("Couldn't export"), SafeFile.Explain(ex));
        }
    }

    private async void OnImportProfile(object? sender, RoutedEventArgs e)
    {
        try
        {
            await Files.OpenAsync(_window, L.T("Import as a profile"), "Fast Flags", new[] { "*.json", "*.txt" }, async (path, file) =>
            {
                // Same rules as the editor's import: entries that aren't real flags are left out.
                var (flags, skipped) = FastFlagValidator.ValidOnly(FastFlagValidator.ParseJson(await File.ReadAllTextAsync(path)));
                if (flags.Count == 0)
                {
                    await MessageDialog.ShowAsync(_window, L.T("Nothing to import"), skipped == 0 ? L.T("That file has no flags.") : L.F($"None of its {skipped} entries is a valid Fast Flag."));
                    return;
                }
                string found = (flags.Count == 1 ? L.T("1 flag found") : L.F($"{flags.Count} flags found")) + (skipped > 0 ? L.F($" ({skipped} invalid left out)") : "") + L.T(". A name for this profile:");
                if (await MessageDialog.PromptAsync(_window, L.T("Import as a profile"), found, Path.GetFileNameWithoutExtension(file), L.T("Import")) is { } name && await MayTakeAsync(name))
                    SaveProfile(name, flags);
            });
        }
        catch (JsonException ex)
        {
            await MessageDialog.ShowAsync(_window, L.T("Couldn't import"), L.F($"That file isn't a Fast Flags JSON: {ex.Message}"));
        }
        catch (Exception ex)
        {
            Logger.Warn("FastFlagsPage::Import", ex.Message);
            await MessageDialog.ShowAsync(_window, L.T("Couldn't import"), SafeFile.Explain(ex));
        }
    }

    private void OnExtraChanged(object? sender, RoutedEventArgs e)
    {
        if (_syncing)
            return;
        FastFlagPresets.PauseLighting = PauseLighting.IsChecked == true;
        FastFlagPresets.PlainSky = PlainSky.IsChecked == true;
        Store.SaveSettings();
        Sync();
    }

    private void OnUseRecommended(object? sender, RoutedEventArgs e)
    {
        if (GraphicsAdvisor.Recommended is not { } recommended)
            return;
        FastFlagPresets.ApplyGraphicsPreset(recommended);
        Store.SaveSettings();
        Sync();
    }

    /// <summary>Checks the segment for the value; with no match, the first one, or none at all for a hand-mixed preset.</summary>
    private static void SelectSegment(Panel host, string? value, bool fallbackToFirst = true)
    {
        var segments = host.Children.OfType<RadioButton>().ToList();
        var match = segments.FirstOrDefault(r => (string?)r.Tag == value) ?? (fallbackToFirst ? segments.First() : null);
        foreach (var segment in segments)
            segment.IsChecked = segment == match;
    }

    private void OnOpenEditor(object? sender, RoutedEventArgs e) => _window.ShowPage(new FastFlagEditorPage(_window));
}
