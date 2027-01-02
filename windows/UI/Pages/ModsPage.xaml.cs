using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BloxCode.Core;
using Microsoft.Win32;

namespace BloxCode.UI.Pages;

/// <summary>
/// Pick-a-file mods (cursor, sounds, game font) on top, the raw Modifications folder below. The
/// slots write into the same folder, so everything still goes through the bootstrapper's mod step.
/// </summary>
public partial class ModsPage : UserControl
{
    private static readonly string AllTab = L.K("All"), PresetsTab = L.K("Ready-made"), AdvancedTab = L.K("Your files");

    private readonly MainWindow _window;
    private readonly KeyboardPlace _place;
    private readonly MediaPlayer _player = new();
    private const int MaxListed = 200;
    private string _tab = AllTab;
    private bool _previewFailed;
    private readonly List<(string Group, Section Section, RowsPanel Rows)> _groups = new();

    public ModsPage(MainWindow window)
    {
        _window = window;
        _place = new(this);
        InitializeComponent();
        Localizer.Apply(this);
        RowTexts.ShowPath(FolderPath, Paths.Modifications);

        // The groups stand with the page's other sections, so each one gets its place among them.
        foreach (var group in ModCatalog.Groups)
        {
            var rows = new RowsPanel();
            var section = new Section { Title = L.T(group.Key), Content = rows };
            Body.Children.Insert(Body.Children.IndexOf(AdvancedCard), section);
            _groups.Add((group.Key, section, rows));
        }

        foreach (string tab in ModCatalog.Groups.Select(g => g.Key).Prepend(PresetsTab).Prepend(AllTab).Append(AdvancedTab))
        {
            var segment = new RadioButton { Content = L.T(tab), GroupName = "modTabs" + GetHashCode(), IsChecked = tab == _tab };
            segment.SetResourceReference(StyleProperty, "Segment");
            segment.Checked += (_, _) =>
            {
                _tab = tab;
                Refresh();
            };
            Tabs.Children.Add(segment);
        }

        // Windows can't always play OGG; say so once instead of failing silently.
        _player.MediaFailed += (_, e) =>
        {
            Logger.Warn("ModsPage::Preview", e.ErrorException.Message);
            if (_previewFailed) return;
            _previewFailed = true;
            MessageDialog.Show(_window, L.T("Windows can't play this one"),
                L.T("This sound's format isn't supported by Windows here (OGG needs Microsoft's Web Media Extensions). Roblox plays it fine in game."));
        };
        Unloaded += (_, _) => _player.Close();
        CleanPreviews();
        Refresh();
        if (EmojiBusy)
            _ = FollowEmojiAsync(asked: false);
    }

    /// <summary>Font and sound previews leave copies in the cache; clear the old ones (in-use ones stay).</summary>
    private static void CleanPreviews()
    {
        foreach (string dir in new[] { "font-preview", "sound-preview" }.Select(d => Path.Combine(Paths.Cache, d)).Where(Directory.Exists))
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(dir))
            {
                try
                {
                    if (Directory.Exists(entry)) Directory.Delete(entry, recursive: true);
                    else File.Delete(entry);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private void Refresh() => _place.Keep(Build);

    private void Build()
    {
        BuildPresets();
        BuildSlots();
        PresetsHost.Visibility = _tab == AllTab || _tab == PresetsTab ? Visibility.Visible : Visibility.Collapsed;
        AdvancedCard.Visibility = _tab == AllTab || _tab == AdvancedTab ? Visibility.Visible : Visibility.Collapsed;
        ResetAllButton.Visibility = ModPresets.CurrentChanges().Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        List<string> mods;
        try
        {
            Directory.CreateDirectory(Paths.Modifications);
            // A folder that can't be read (permissions, a file in use) is skipped, not fatal to the page.
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            mods = Directory.EnumerateFiles(Paths.Modifications, "*", options)
                .Select(f => Path.GetRelativePath(Paths.Modifications, f))
                .Where(r => !r.Equals("README.txt", StringComparison.OrdinalIgnoreCase))
                .OrderBy(r => r)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn("ModsPage::Refresh", ex.Message);
            mods = new();
        }

        // A texture pack has thousands: listed whole, opening this page or touching a switch on it froze the window for seconds.
        ModList.ItemsSource = mods.Count <= MaxListed ? mods : mods.Take(MaxListed).Append(L.F($"and {mods.Count - MaxListed} more, in the folder")).ToList();
        AdvancedCard.Title = mods.Count == 0 ? L.T(AdvancedTab) : L.F($"Your files ({mods.Count})");
        EmptyState.Visibility = mods.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ModList.Visibility = mods.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    // ===== Presets (Bloxstrap's, see ModPresets) =====

    /// <summary>The emoji font coming down, whichever page asked for it: each visit makes a new one, and a second download would race the first.</summary>
    private static Task? _emoji;
    private static bool EmojiBusy => _emoji is { IsCompleted: false };

    private void BuildPresets()
    {
        PresetRows.Children.Clear();

        var cursor = ModPresets.CurrentCursor();
        AddPreset(L.T("Mouse cursor"), L.T("Roblox's arrow from 2006 or 2013."), wide: true,
            Choices(ModPresets.CursorOptions.Select(o => (o.Label, o.Style == cursor, (Action)(() => Run(() => ModPresets.SetCursor(o.Style)))))));

        foreach (var preset in ModPresets.Toggles)
        {
            var toggle = new CheckBox { IsChecked = ModPresets.IsOn(preset) }.Styled("Toggle");
            toggle.Checked += (_, _) => Run(() => ModPresets.Set(preset, true));
            toggle.Unchecked += (_, _) => Run(() => ModPresets.Set(preset, false));
            AddPreset(preset.Title, preset.Description, wide: false, toggle);
        }

        var emoji = ModPresets.CurrentEmoji();
        string emojiText = EmojiBusy ? L.T("Downloading the font…")
            : emoji is null ? L.T("You have your own emoji font in the Mods folder; picking one here replaces it.")
            : L.T("Emoji in chat and names. The fonts download from Bloxstrap's server when you pick one.");
        var emojiChoices = Choices(ModPresets.EmojiOptions.Select(o => (o.Label, o.Style == emoji, (Action)(() => PickEmoji(o.Style)))));
        emojiChoices.IsEnabled = !EmojiBusy;
        var row = new SettingRow { Title = L.T("Emoji style"), Description = emojiText, Content = emojiChoices };
        RowsPanel.SetWide(row, true);
        PresetRows.Children.Add(row);
    }

    private void AddPreset(string title, string description, bool wide, FrameworkElement control)
    {
        var row = new SettingRow { Title = title, Description = description, Actions = control };
        RowsPanel.SetWide(row, wide);
        PresetRows.Children.Add(row);
    }

    /// <summary>A choice; each option runs its action when picked.</summary>
    private static Flow Choices(IEnumerable<(string Label, bool Selected, Action Pick)> options)
    {
        var panel = new Flow();
        string group = "preset" + Guid.NewGuid().ToString("N");
        foreach (var (label, selected, pick) in options)
        {
            var segment = new RadioButton { Content = L.T(label), GroupName = group, IsChecked = selected };
            segment.SetResourceReference(StyleProperty, "Segment");
            segment.Checked += (_, _) => { if (!selected) pick(); };
            panel.Children.Add(segment);
        }
        return panel;
    }

    private void PickEmoji(EmojiStyle style)
    {
        if (EmojiBusy)
            return;
        _emoji = SetEmojiAsync(style);
        _ = FollowEmojiAsync(asked: true);
    }

    private static async Task SetEmojiAsync(EmojiStyle style)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await ModPresets.SetEmojiAsync(style, App.Http, cts.Token);
    }

    /// <summary>Shows that the font is coming, and then what came. Only the page that asked tells what went wrong, so it is told once.</summary>
    private async Task FollowEmojiAsync(bool asked)
    {
        Refresh();
        try
        {
            await _emoji!;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            if (asked)
            {
                Logger.Warn("ModsPage::PickEmoji", ex.Message);
                if (_window.IsVisible)
                    MessageDialog.Show(_window, L.T("Couldn't change the emoji font"),
                        ex is OperationCanceledException ? L.T("The download took too long. Check your connection and try again.")
                        : ex is HttpRequestException ? L.T("No connection. Check your internet and try again.") : SafeFile.Explain(ex));
            }
        }
        Refresh();
    }

    // ===== Slots =====

    private void BuildSlots()
    {
        foreach (var (group, section, rows) in _groups)
        {
            section.Visibility = _tab == AllTab || _tab == group ? Visibility.Visible : Visibility.Collapsed;
            rows.Children.Clear();
            if (section.Visibility == Visibility.Visible)
            {
                var slots = ModCatalog.Groups.Single(g => g.Key == group).ToList();
                rows.Margin = new Thickness(0, slots.Count == 1 ? -10 : 0, 0, 0);   // Its sentence stands under the title, as a section's does.
                foreach (var slot in slots)
                    rows.Children.Add(SlotRow(slot, alone: slots.Count == 1));
                // One file in the group: its buttons go beside the group's title, which already says what it is.
                section.Actions = slots.Count == 1 ? SlotButtons(slots[0], ModCatalog.CurrentFile(slots[0])) : null;
            }
        }
    }

    private Flow SlotButtons(ModSlot slot, string? current)
    {
        var buttons = new Flow();
        if (slot.Kind == ModKind.Sound)
        {
            var play = new Button { Content = "\uE768", FontSize = 12, Width = 36, Height = 36, Padding = new Thickness(),
                ToolTip = current is null ? L.T("Play Roblox's sound") : L.T("Play your sound") }.Styled("Button.Ghost");
            System.Windows.Automation.AutomationProperties.SetName(play, L.F($"{play.ToolTip}: {slot.Title}"));
            play.SetResourceReference(Control.FontFamilyProperty, "Font.Icons");
            play.Click += (_, _) => PlaySound(slot, current);
            buttons.Children.Add(play);
        }
        var choose = new Button { Content = L.T("Change…"), ToolTip = L.T("Choose file…") }.Styled("Button.Secondary");
        System.Windows.Automation.AutomationProperties.SetName(choose, L.F($"Choose a file for {slot.Title}"));
        choose.Click += (_, _) => Pick(slot);
        buttons.Children.Add(choose);
        if (current is not null)
        {
            var reset = new Button { Content = L.T("Reset") }.Styled("Button.Ghost");
            System.Windows.Automation.AutomationProperties.SetName(reset, L.F($"Reset {slot.Title}"));
            reset.Click += (_, _) => Run(() => ModCatalog.Reset(slot));
            buttons.Children.Add(reset);
        }
        return buttons;
    }

    private FrameworkElement SlotRow(ModSlot slot, bool alone)
    {
        string? current = ModCatalog.CurrentFile(slot);
        var row = new SettingRow { Title = alone ? "" : slot.Title, Description = slot.Description, Picture = Preview(slot, current), Actions = alone ? null : SlotButtons(slot, current) };
        if (current is not null)
        {
            var info = new FileInfo(current);
            row.Status(ModPresets.OwnerOf(slot.Targets[0]) is { } preset
                ? L.F($"In use: {preset.Title}")
                : L.F($"Yours, {Size(info.Length)}, changed {Dates.Short(info.LastWriteTime)}"), "Brush.Accent");
        }

        RowsPanel.SetWide(row, alone);
        // A file from Explorer can be dropped anywhere on the row, which says so while it is over it.
        (row.AllowDrop, row.ToolTip) = (true, L.F($"{slot.FileTypes}. You can drop a file here."));
        row.Loaded += (_, _) =>
        {
            if (VisualTreeHelper.GetChildrenCount(row) > 0 && VisualTreeHelper.GetChild(row, 0) is Panel all)
                all.Background = Brushes.Transparent;   // Its empty places answer too.
        };
        var outline = new DropOutline(row);
        row.DragOver += (_, e) =>
        {
            bool fits = DroppedFile(e) is { } f && ModCatalog.Accepts(slot, f);
            e.Effects = fits ? DragDropEffects.Copy : DragDropEffects.None;
            outline.Show(fits);
            e.Handled = true;
        };
        row.DragLeave += (_, _) => outline.Show(false);
        row.Drop += (_, e) =>
        {
            outline.Show(false);
            if (DroppedFile(e) is { } file)
                Run(() => ModCatalog.Apply(slot, file));
        };
        return row;
    }

    /// <summary>A 44 px tile with what the slot really looks like: the cursor's image, or "Aa" in the chosen font. Otherwise none.</summary>
    private FrameworkElement? Preview(ModSlot slot, string? current)
    {
        FrameworkElement? content = slot.Kind switch
        {
            ModKind.Image when LoadImage(current ?? RobloxOriginal(slot)) is { } image =>
                new Image { Source = image, Width = 32, Height = 32, Stretch = Stretch.Uniform },
            ModKind.Font when current is not null => FontSample(current),
            _ => null,
        };
        if (content is null)
            return null;
        content.HorizontalAlignment = HorizontalAlignment.Center;
        content.VerticalAlignment = VerticalAlignment.Center;
        var tile = new StyleBox { Width = 44, Height = 44, VerticalAlignment = VerticalAlignment.Top, Child = content };
        tile.SetResourceReference(StyleBox.BackgroundProperty, "Brush.SurfaceAlt");
        return tile;
    }

    /// <summary>Roblox's own file for the slot, from the installed version (its backup once a mod replaced it).</summary>
    private static string? RobloxOriginal(ModSlot slot)
    {
        if (Store.State.VersionGuid is not { } guid)
            return null;
        string rel = slot.Targets[0].Replace('/', '\\');
        string version = Path.Combine(Paths.Versions, guid);
        string backup = Path.Combine(version, ".bloxcode-originals", rel);
        string file = Path.Combine(version, rel);
        return File.Exists(backup) ? backup : File.Exists(file) ? file : null;
    }

    private static BitmapImage? LoadImage(string? path)
    {
        if (path is null || !File.Exists(path))
            return null;
        try
        {
            // OnLoad reads the whole file now, so the mod can still be replaced or deleted.
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or FileFormatException or ArgumentException or UnauthorizedAccessException)
        {
            // Not an image after all (one put in the folder by hand): the row shows no picture.
            Logger.Warn("ModsPage::LoadImage", $"{Path.GetFileName(path)}: {ex.Message}");
            return null;
        }
    }

    // The page is made again at every change: each time with another copy of the font would fill the cache.
    private (string Font, long Size, DateTime Written) _sampled;
    private FontFamily? _sample;

    private TextBlock FontSample(string font)
    {
        var sample = new TextBlock { Text = "Aa", FontSize = 20 };
        sample.SetResourceReference(TextBlock.ForegroundProperty, "Brush.OnSurface");
        try
        {
            var file = new FileInfo(font);
            var now = (font, file.Length, file.LastWriteTimeUtc);
            if (_sample is not null && _sampled == now)
            {
                sample.FontFamily = _sample;
                return sample;
            }
            // WPF keeps font files open, so it reads a throwaway copy rather than the mod itself.
            string dir = Path.Combine(Paths.Cache, "font-preview", DateTime.UtcNow.Ticks.ToString());
            Directory.CreateDirectory(dir);
            string copy = Path.Combine(dir, "preview" + Path.GetExtension(font));
            File.Copy(font, copy);
            var face = new GlyphTypeface(new Uri(copy));
            string family = face.FamilyNames.Values.FirstOrDefault() ?? "";
            sample.FontFamily = _sample = new FontFamily(new Uri(dir + "\\"), "./#" + family);
            _sampled = now;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileFormatException or ArgumentException)
        {
            Logger.Warn("ModsPage::FontSample", ex.Message);
        }
        return sample;
    }

    /// <summary>Plays the slot's sound: the custom one, or Roblox's own from the installed version.</summary>
    private void PlaySound(ModSlot slot, string? current)
    {
        string? file = current ?? RobloxOriginal(slot);
        if (file is null)
        {
            MessageDialog.Show(_window, L.T("Nothing to play yet"), L.T("Roblox's own sounds show up here after Blox Code has downloaded Roblox once."));
            return;
        }
        try
        {
            // A throwaway copy, so the player never holds the mod file open.
            string dir = Path.Combine(Paths.Cache, "sound-preview");
            Directory.CreateDirectory(dir);
            string copy = Path.Combine(dir, "preview-" + DateTime.UtcNow.Ticks + Path.GetExtension(file));
            File.Copy(file, copy);
            _player.Close();
            _player.Open(new Uri(copy));
            _player.Play();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn("ModsPage::Preview", ex.Message);
        }
    }

    private void OnResetAll(object sender, RoutedEventArgs e)
    {
        var (swapped, presets, emoji, count) = ModPresets.CurrentChanges();
        if (count == 0 || !MessageDialog.Ask(_window, count == 1 ? L.T("Reset 1 mod?") : L.F($"Reset {count} mods?"),
                L.T("Roblox's own cursor, sounds, font and emoji come back on the next launch. Other files in the Mods folder stay."), L.T("Reset all"), L.T("Cancel")))
            return;
        Run(() =>
        {
            foreach (var preset in presets) ModPresets.Set(preset, false);
            foreach (var slot in swapped) ModCatalog.Reset(slot);
            if (emoji) ModPresets.SetEmojiAsync(EmojiStyle.Default, App.Http, CancellationToken.None).GetAwaiter().GetResult(); // only deletes: nothing to wait for
        });
    }

    private static string? DroppedFile(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files && File.Exists(files[0]) ? files[0] : null;

    private void Pick(ModSlot slot)
    {
        string patterns = string.Join(";", slot.Extensions.Select(x => "*" + x));
        var picker = new OpenFileDialog { Title = L.F($"Choose a file for {slot.Title}"), Filter = $"{slot.FileTypes}|{patterns}" };
        if (picker.ShowDialog(_window) == true)
            Run(() => ModCatalog.Apply(slot, picker.FileName));
    }

    private void Run(Action change)
    {
        try
        {
            change();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Logger.Warn("ModsPage::Run", ex.Message);
            MessageDialog.Show(_window, L.T("Couldn't change that mod"), SafeFile.Explain(ex));
        }
        Refresh();
    }

    private static string Size(long bytes) => bytes < 1024 * 1024 ? $"{Math.Max(1, bytes / 1024)} KB" : $"{bytes / (1024.0 * 1024):0.#} MB";

    private void OnRefresh(object sender, RoutedEventArgs e) => Refresh();

    private void OnOpenFolder(object sender, RoutedEventArgs e) =>
        Shell.Open(Paths.Modifications, Window.GetWindow(this));
}

/// <summary>The line around a row while a file it can take is over it. It is drawn over the row, which stays a row for its panel.</summary>
internal sealed class DropOutline : Adorner
{
    public DropOutline(UIElement row) : base(row) => IsHitTestVisible = false;

    public void Show(bool yes)
    {
        if (yes == Parent is not null || AdornerLayer.GetAdornerLayer(AdornedElement) is not { } layer)
            return;
        if (yes)
            layer.Add(this);
        else
            layer.Remove(this);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double round = ThemeManager.Style == AppStyle.Manual ? 4 : 0;
        var line = new Pen((Brush)FindResource("Brush.AccentLine"), 2);
        dc.DrawRoundedRectangle(null, line, new Rect(-8, -7, AdornedElement.RenderSize.Width + 16, AdornedElement.RenderSize.Height + 14), round, round);
    }
}

internal static class StyleExtensions
{
    /// <summary>Applies a style from the app's resources to a control built in code.</summary>
    public static T Styled<T>(this T element, string key) where T : FrameworkElement
    {
        element.SetResourceReference(FrameworkElement.StyleProperty, key);
        return element;
    }
}
