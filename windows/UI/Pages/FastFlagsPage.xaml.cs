using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using BloxCode.Core;

namespace BloxCode.UI.Pages;

public partial class FastFlagsPage : UserControl
{
    private static readonly (string Label, string? Value)[] RendererOptions =
        { (L.K("Auto"), nameof(RenderingMode.Default)), ("D3D11", nameof(RenderingMode.D3D11)), ("Vulkan", nameof(RenderingMode.Vulkan)), ("OpenGL", nameof(RenderingMode.OpenGL)) };

    private readonly MainWindow _window;
    private bool _syncing;

    public FastFlagsPage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);
        BuildSegments(GraphicsSegments, "graphics", GraphicsPresetText.Options, v => FastFlagPresets.ApplyGraphicsPreset(Enum.Parse<GraphicsPreset>(v!)));
        BuildSegments(RendererSegments, "renderer", RendererOptions, v => FastFlagPresets.Renderer = Enum.Parse<RenderingMode>(v!));
        BuildSegments(MsaaSegments, "msaa", FastFlagPresets.MsaaModes, v => FastFlagPresets.MsaaSamples = v);
        foreach (int cap in OptimizePlan.FrameCaps)
        {
            var segment = new RadioButton { Content = cap < 0 ? L.T("Default") : cap.ToString(System.Globalization.CultureInfo.InvariantCulture), GroupName = "cap" + GetHashCode(), Tag = cap };
            segment.SetResourceReference(StyleProperty, "Segment");
            segment.Checked += (_, _) =>
            {
                if (!_loadingGameSettings && (!Optimizer.CanChangeRobloxSettings || !RobloxSettingsFile.WriteFrameCap(cap)))
                    LoadGameSettings();   // Opened meanwhile, or not writable: show what it really is.
            };
            FrameCapSegments.Children.Add(segment);
        }

        Sync();
        LoadGameSettings();
        // Roblox may have been opened or closed while the person was away from this window.
        Loaded += (_, _) =>
        {
            _window.Activated += OnBack;
            _window.Closing += OnLeaving;
        };
        Unloaded += (_, _) =>
        {
            _window.Activated -= OnBack;
            _window.Closing -= OnLeaving;
            SaveIfMoved();
        };
        _settingsSave.Tick += (_, _) => SaveGameSettings();
    }

    private void OnBack(object? sender, EventArgs e)
    {
        SaveIfMoved();
        LoadGameSettings();
    }

    private void OnLeaving(object? sender, System.ComponentModel.CancelEventArgs e) => SaveIfMoved();

    // ---- Roblox's own settings (GlobalBasicSettings_13.xml) --------------------------------------

    private readonly DispatcherTimer _settingsSave = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private bool _loadingGameSettings;

    /// <summary>Shows Roblox's current values; read-only while a Roblox window is open (it rewrites the file when it closes).</summary>
    private void LoadGameSettings()
    {
        var settings = RobloxSettingsFile.Read();
        bool open = !Optimizer.CanChangeRobloxSettings;
        GameSettingsCard.IsEnabled = settings is not null && !open;
        GameSettingsNote.Title = settings is null ? L.T("Roblox hasn't saved its settings on this PC yet.") : L.T("Close Roblox to change these options.");
        GameSettingsNote.Description = settings is null ? L.T("Open it once, then come back.") : L.T("It saves its own settings when it closes and would undo yours.");
        Motion.Show(GameSettingsNote, !GameSettingsCard.IsEnabled);
        if (settings is null)
            return;

        _loadingGameSettings = true;
        Sensitivity.Value = settings.MouseSensitivity;
        Volume.Value = Math.Round(settings.Volume * 100);
        Quality.Value = settings.Quality;
        GameFullscreen.IsChecked = settings.Fullscreen;
        GameStats.IsChecked = settings.PerformanceStats;
        GameInvert.IsChecked = settings.InvertCamera;
        GameMotion.IsChecked = settings.ReducedMotion;
        int? limit = RobloxSettingsFile.ReadFrameCap();
        FrameCapRow.IsEnabled = limit is not null;
        foreach (var segment in FrameCapSegments.Children.OfType<RadioButton>())
            segment.IsChecked = (int)segment.Tag == limit;
        _loadingGameSettings = false;
        ShowGameSettingValues();
    }

    private void ShowGameSettingValues()
    {
        SensitivityValue.Text = L.F($"{Sensitivity.Value:0.00}");
        VolumeValue.Text = $"{Volume.Value:0}%";
        QualityValue.Text = Quality.Value < 1 ? L.T("Auto") : $"{Quality.Value:0}";
    }

    private void OnGameSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingGameSettings || !IsLoaded)
            return;
        ShowGameSettingValues();
        // Written once a slider stops: on every step of it the file and the open programs were gone through again.
        _settingsSave.Stop();
        _settingsSave.Start();
    }

    private void SaveIfMoved()
    {
        if (_settingsSave.IsEnabled)
            SaveGameSettings();
    }

    private void SaveGameSettings()
    {
        _settingsSave.Stop();
        if (!Optimizer.CanChangeRobloxSettings)
        {
            LoadGameSettings();   // Roblox was opened meanwhile: show its values, locked
            return;
        }
        if (!RobloxSettingsFile.Write(new RobloxGameSettings(Sensitivity.Value, Volume.Value / 100, (int)Quality.Value,
                GameFullscreen.IsChecked == true, GameStats.IsChecked == true, GameMotion.IsChecked == true, GameInvert.IsChecked == true)))
            LoadGameSettings();   // It wasn't saved: what the file says, not what was asked.
    }

    // ---- Profiles: named copies of the whole flag set -------------------------------------------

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
        (_place ??= new(ProfileChips)).Keep(() =>
        {
            ProfileChips.Children.Clear();
            foreach (var (name, flags) in profiles.OrderBy(p => p.Key, StringComparer.CurrentCultureIgnoreCase))
                ProfileChips.Children.Add(ProfileChip(name, flags, name == active));
        });
    }

    private KeyboardPlace? _place;

    private RadioButton ProfileChip(string name, Dictionary<string, string> flags, bool active)
    {
        string count = flags.Count == 1 ? L.T("1 flag") : L.F($"{flags.Count} flags");
        var chip = new RadioButton
        {
            Content = name,
            IsChecked = active,
            GroupName = "profile" + GetHashCode(),
            ToolTip = active ? L.F($"In use ({count})") : L.F($"Switch to {name} ({count})"),
        }.Styled("Segment");
        chip.Click += (_, _) => ApplyProfile(name);

        var menu = new ContextMenu();
        void Add(string header, Action action) { var item = new MenuItem { Header = header }; item.Click += (_, _) => action(); menu.Items.Add(item); }
        Add(L.T("Use this profile"), () => ApplyProfile(name));
        Add(L.T("Update with current flags"), () =>
        {
            Store.Settings.FastFlagProfiles[name] = new(Store.Settings.FastFlags);
            Store.SaveSettings();
            RefreshProfiles();
        });
        Add(L.T("Rename…"), () =>
        {
            if (MessageDialog.Prompt(_window, L.T("Rename profile"), L.T("A new name for this set of flags."), name, L.T("Rename")) is not { } renamed || renamed == name)
                return;
            if (Store.Settings.FastFlagProfiles.ContainsKey(renamed) &&
                !MessageDialog.Ask(_window, L.F($"Replace {renamed}?"), L.T("Another profile already has this name; renaming replaces it."), L.T("Replace"), L.T("Cancel")))
                return;
            GameProfiles.RenameProfile(name, renamed);
            Store.SaveSettings();
            RefreshProfiles();
        });
        Add(L.T("Export to a file…"), () => ExportProfile(name, flags));
        Add(L.T("Delete"), () =>
        {
            if (!MessageDialog.Ask(_window, L.F($"Delete {name}?"), L.T("Only the saved profile goes; the flags you have now stay as they are."), L.T("Delete"), L.T("Cancel"), danger: true))
                return;
            GameProfiles.RemoveProfile(name);
            Store.SaveSettings();
            RefreshProfiles();
        });
        chip.ContextMenu = menu;
        return chip;
    }

    private void ApplyProfile(string name)
    {
        if (!Store.Settings.FastFlagProfiles.TryGetValue(name, out var flags))
            return;
        // Unsaved flags would be lost: offer to keep them first.
        bool saved = Store.Settings.FastFlags.Count == 0 || Store.Settings.FastFlagProfiles.Values.Any(p => SameFlags(p, Store.Settings.FastFlags));
        if (!saved && !MessageDialog.Ask(_window, L.F($"Switch to {name}?"),
                L.T("The flags you have now aren't saved in a profile and will be replaced. Save them first with \"Save current as…\" if you want them back later."),
                L.T("Switch"), L.T("Cancel")))
        {
            RefreshProfiles();   // The chip clicked is marked already; nothing changed.
            return;
        }
        FastFlagPresets.ReplaceAll(flags);
        Store.SaveSettings();
        Sync();
    }

    private void OnSaveProfile(object sender, RoutedEventArgs e)
    {
        if (MessageDialog.Prompt(_window, L.T("Save as a profile"), Store.Settings.FastFlags.Count == 1 ? L.T("A name for the flag you have now.") : L.F($"A name for the {Store.Settings.FastFlags.Count} flags you have now."), "", L.T("Save")) is not { } name)
            return;
        if (Store.Settings.FastFlagProfiles.ContainsKey(name) &&
            !MessageDialog.Ask(_window, L.F($"Replace {name}?"), L.T("A profile with this name already exists."), L.T("Replace"), L.T("Cancel")))
            return;
        Store.Settings.FastFlagProfiles[name] = new(Store.Settings.FastFlags);
        Store.SaveSettings();
        RefreshProfiles();
    }

    private void ExportProfile(string name, Dictionary<string, string> flags)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = string.Concat(name.Split(Path.GetInvalidFileNameChars())) + ".json",
            Filter = "Fast Flags (*.json)|*.json",
        };
        if (dialog.ShowDialog(_window) != true)
            return;
        try
        {
            File.WriteAllText(dialog.FileName, System.Text.Json.JsonSerializer.Serialize(flags, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            MessageDialog.Show(_window, L.T("Couldn't export"), SafeFile.Explain(ex));
        }
    }

    private void OnImportProfile(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = L.T("Fast Flags (*.json;*.txt)|*.json;*.txt|All files|*.*") };
        if (dialog.ShowDialog(_window) != true)
            return;
        try
        {
            // Same rules as the editor's import: entries that aren't real flags are left out.
            var (flags, skipped) = FastFlagValidator.ValidOnly(FastFlagValidator.ParseJson(File.ReadAllText(dialog.FileName)));
            if (flags.Count == 0)
            {
                MessageDialog.Show(_window, L.T("Nothing to import"), skipped == 0 ? L.T("That file has no flags.") : L.F($"None of its {skipped} entries is a valid Fast Flag."));
                return;
            }
            string found = (flags.Count == 1 ? L.T("1 flag found") : L.F($"{flags.Count} flags found")) + (skipped > 0 ? L.F($" ({skipped} invalid left out)") : "") + L.T(". A name for this profile:");
            if (MessageDialog.Prompt(_window, L.T("Import as a profile"), found, Path.GetFileNameWithoutExtension(dialog.FileName), L.T("Import")) is not { } name)
                return;
            if (Store.Settings.FastFlagProfiles.ContainsKey(name) &&
                !MessageDialog.Ask(_window, L.F($"Replace {name}?"), L.T("A profile with this name already exists."), L.T("Replace"), L.T("Cancel")))
                return;
            Store.Settings.FastFlagProfiles[name] = flags;
            Store.SaveSettings();
            RefreshProfiles();
        }
        catch (Exception ex)
        {
            MessageDialog.Show(_window, L.T("Couldn't import"), L.F($"That file isn't a Fast Flags JSON: {ex.Message}"));
        }
    }

    private void BuildSegments(Panel host, string group, (string Label, string? Value)[] options, Action<string?> apply)
    {
        foreach (var (label, value) in options)
        {
            var segment = new RadioButton { Content = L.T(label), GroupName = group + GetHashCode(), Tag = value };
            segment.SetResourceReference(StyleProperty, "Segment");
            if (host == GraphicsSegments)
                (segment.Height, segment.Padding) = (40, new Thickness(20, 0, 20, 0));
            segment.Checked += (_, _) =>
            {
                if (_syncing) return;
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
        ExclusiveFullscreen.IsChecked = FastFlagPresets.UseExclusiveFullscreen;
        DisableScaling.IsChecked = FastFlagPresets.DisableScaling;
        PauseLighting.IsChecked = FastFlagPresets.PauseLighting;
        PlainSky.IsChecked = FastFlagPresets.PlainSky;

        if (GraphicsAdvisor.Recommended is { } recommended && GraphicsAdvisor.Gpu is { } gpu)
        {
            bool current = graphics == recommended;
            string card = PartsStrip.Plain(gpu.Describe());
            RecommendRow.Title = L.F($"For your {card}, the best is {GraphicsPresetText.Name(recommended)}.");
            Motion.Show(RecommendRow, !current);
            if (current)
                GraphicsHint.Text += " " + L.F($"It's the best one for your {card}.");
        }
        SelectSegment(RendererSegments, FastFlagPresets.Renderer.ToString());
        SelectSegment(MsaaSegments, FastFlagPresets.MsaaSamples);

        _syncing = false;

        int custom = Store.Settings.FastFlags.Keys.Count(k => !FastFlagPresets.PresetFlags.Contains(k));
        EditorSection.Description = custom switch
        {
            0 => L.T("For those who already know Fast Flags: add your own or paste a JSON."),
            1 => L.T("You have 1 flag of your own."),
            _ => L.F($"You have {custom} flags of your own."),
        };
        RefreshProfiles();
    }

    /// <summary>Checks the segment for the value; with no match, the first one, or none at all for a hand-mixed preset.</summary>
    private static void SelectSegment(Panel host, string? value, bool fallbackToFirst = true)
    {
        var segments = host.Children.OfType<RadioButton>().ToList();
        var match = segments.FirstOrDefault(r => (string?)r.Tag == value) ?? (fallbackToFirst ? segments.First() : null);
        foreach (var segment in segments)
            segment.IsChecked = segment == match;
    }

    private void OnPresetChanged(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        FastFlagPresets.UseExclusiveFullscreen = ExclusiveFullscreen.IsChecked == true;
        FastFlagPresets.DisableScaling = DisableScaling.IsChecked == true;
        FastFlagPresets.PauseLighting = PauseLighting.IsChecked == true;
        FastFlagPresets.PlainSky = PlainSky.IsChecked == true;
        Store.SaveSettings();
        Sync();
    }

    private void OnUseRecommended(object sender, RoutedEventArgs e)
    {
        if (GraphicsAdvisor.Recommended is not { } recommended)
            return;
        FastFlagPresets.ApplyGraphicsPreset(recommended);
        Store.SaveSettings();
        Sync();
    }

    private void OnOpenEditor(object sender, RoutedEventArgs e) => _window.ShowPage(new FastFlagEditorPage(_window));
}
