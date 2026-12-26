using System.Windows;
using System.Windows.Controls;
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
    private static readonly string AllTab = L.K("All"), PresetsTab = L.K("Presets"), AdvancedTab = L.K("Your files");

    private readonly MainWindow _window;
    private readonly MediaPlayer _player = new();
    private string _tab = AllTab;
    private bool _previewFailed;

    public ModsPage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);
        FolderPath.Text = Paths.Modifications;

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

    private void Refresh()
    {
        BuildPresets();
        BuildSlots();
        PresetsHost.Visibility = _tab == AllTab || _tab == PresetsTab ? Visibility.Visible : Visibility.Collapsed;
        Groups.Visibility = _tab == AdvancedTab || _tab == PresetsTab ? Visibility.Collapsed : Visibility.Visible;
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

        ModList.ItemsSource = mods;
        CountText.Text = mods.Count == 1 ? L.T("1 file") : L.F($"{mods.Count} files");
        EmptyState.Visibility = mods.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ModList.Visibility = mods.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    // ===== Presets (Bloxstrap's, see ModPresets) =====

    private bool _emojiBusy;

    private void BuildPresets()
    {
        PresetsHost.Children.Clear();
        PresetsHost.Children.Add(new TextBlock { Text = L.T("presets · from bloxstrap") }.Styled("Text.Group"));
        var rows = new StackPanel();

        var cursor = ModPresets.CurrentCursor();
        rows.Children.Add(PresetRow("", L.T("Mouse cursor"), L.T("Roblox's arrow from 2006 or 2013."),
            Segments(ModPresets.CursorOptions.Select(o => (o.Label, o.Style == cursor, (Action)(() => Run(() => ModPresets.SetCursor(o.Style))))))));

        foreach (var preset in ModPresets.Toggles)
        {
            rows.Children.Add(new Border().Styled("Divider"));
            var toggle = new CheckBox { IsChecked = ModPresets.IsOn(preset), VerticalAlignment = VerticalAlignment.Center }.Styled("Toggle");
            System.Windows.Automation.AutomationProperties.SetName(toggle, preset.Title);
            toggle.Checked += (_, _) => Run(() => ModPresets.Set(preset, true));
            toggle.Unchecked += (_, _) => Run(() => ModPresets.Set(preset, false));
            rows.Children.Add(PresetRow(preset == ModPresets.OldCharacterSounds ? "" : "", preset.Title, preset.Description, toggle));
        }

        rows.Children.Add(new Border().Styled("Divider"));
        var emoji = ModPresets.CurrentEmoji();
        string emojiText = _emojiBusy ? L.T("Downloading the font…")
            : emoji is null ? L.T("You have your own emoji font in the Modifications folder; picking one here replaces it.")
            : L.T("Emoji in chat and names. The fonts download from Bloxstrap's server when you pick one.");
        var emojiSegments = Segments(ModPresets.EmojiOptions.Select(o => (o.Label, o.Style == emoji, (Action)(() => PickEmoji(o.Style)))));
        emojiSegments.IsEnabled = !_emojiBusy;
        rows.Children.Add(PresetRow("", L.T("Emoji style"), emojiText, emojiSegments, stacked: true));

        PresetsHost.Children.Add(new Border { Child = rows }.Styled("Card"));
    }

    /// <summary>A preset row: icon tile, title and description, and its control on the right (or below).</summary>
    private static FrameworkElement PresetRow(string glyph, string title, string description, FrameworkElement control, bool stacked = false)
    {
        var tile = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        var icon = new TextBlock { Text = glyph, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center }.Styled("Text.Icon");
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Accent");
        tile.Child = icon;
        DockPanel.SetDock(tile, Dock.Left);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        text.Children.Add(new TextBlock { Text = title }.Styled("Text.H2"));
        text.Children.Add(new TextBlock { Text = description, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap }.Styled("Text.Muted"));

        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        row.Children.Add(tile);
        if (stacked)
        {
            control.HorizontalAlignment = HorizontalAlignment.Left;
            control.Margin = new Thickness(0, 10, 0, 0);
            text.Children.Add(control);
            row.Children.Add(text);
            return row;
        }
        control.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(control, Dock.Right);
        row.Children.Add(control);
        row.Children.Add(text);
        return row;
    }

    /// <summary>A pill-shaped segmented control; each option runs its action when picked.</summary>
    private FrameworkElement Segments(IEnumerable<(string Label, bool Selected, Action Pick)> options)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        string group = "preset" + Guid.NewGuid().ToString("N");
        foreach (var (label, selected, pick) in options)
        {
            var segment = new RadioButton { Content = L.T(label), GroupName = group, IsChecked = selected };
            segment.SetResourceReference(StyleProperty, "Segment");
            segment.Checked += (_, _) => { if (!selected) pick(); };
            panel.Children.Add(segment);
        }
        return new Border { Child = panel }.Styled("Segmented");
    }

    private async void PickEmoji(EmojiStyle style)
    {
        _emojiBusy = true;
        Refresh();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            await ModPresets.SetEmojiAsync(style, App.Http, cts.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Logger.Warn("ModsPage::PickEmoji", ex.Message);
            MessageDialog.Show(_window, L.T("Couldn't change the emoji font"), ex is OperationCanceledException ? L.T("The download took too long. Check your connection and try again.") : ex.Message);
        }
        finally
        {
            _emojiBusy = false;
            Refresh();
        }
    }

    // ===== Slots =====

    private void BuildSlots()
    {
        Groups.Children.Clear();
        foreach (var group in ModCatalog.Groups.Where(g => _tab == AllTab || g.Key == _tab))
        {
            Groups.Children.Add(new TextBlock { Text = L.T(group.Key).ToLowerInvariant() }.Styled("Text.Group"));
            var rows = new StackPanel();

            bool first = true;
            foreach (var slot in group)
            {
                if (!first)
                    rows.Children.Add(new Border().Styled("Divider"));
                rows.Children.Add(SlotRow(slot));
                first = false;
            }
            Groups.Children.Add(new Border { Child = rows }.Styled("Card"));
        }
    }

    private FrameworkElement SlotRow(ModSlot slot)
    {
        string? current = ModCatalog.CurrentFile(slot);

        var choose = new Button { Content = current is null ? L.T("Choose file…") : L.T("Change…"), Margin = new Thickness(6, 0, 0, 0) }.Styled("Button.Secondary");
        choose.Click += (_, _) => Pick(slot);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (slot.Kind == ModKind.Sound)
        {
            var play = new Button { Content = "", FontSize = 12, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 4, 0),
                ToolTip = current is null ? L.T("Play Roblox's sound") : L.T("Play your sound") }.Styled("Button.Ghost");
            play.SetResourceReference(Control.FontFamilyProperty, "Font.Icons");
            play.Click += (_, _) => PlaySound(slot, current);
            buttons.Children.Add(play);
        }
        if (current is not null)
        {
            var reset = new Button { Content = L.T("Reset") }.Styled("Button.Ghost");
            reset.Click += (_, _) => Run(() => ModCatalog.Reset(slot));
            buttons.Children.Add(reset);
        }
        buttons.Children.Add(choose);
        DockPanel.SetDock(buttons, Dock.Right);

        var status = new TextBlock { Margin = new Thickness(0, 3, 0, 0), FontSize = 12 };
        if (current is null)
        {
            status.Text = L.T("Roblox default");
            status.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted");
        }
        else
        {
            var info = new FileInfo(current);
            status.Text = ModPresets.OwnerOf(slot.Targets[0]) is { } preset
                ? L.F($"From the {preset.Title} preset")
                : L.F($"Custom · {Size(info.Length)} · changed {info.LastWriteTime:d MMM}");
            status.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Accent");
        }

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        text.Children.Add(new TextBlock { Text = slot.Title, FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = slot.Description }.Styled("Text.Muted"));
        text.Children.Add(status);

        var preview = Preview(slot, current);
        DockPanel.SetDock(preview, Dock.Left);

        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4), Background = Brushes.Transparent, AllowDrop = true, ToolTip = L.F($"{slot.FileTypes} · drop a file here") };
        row.Children.Add(buttons);
        row.Children.Add(preview);
        row.Children.Add(text);

        // Drag a file from Explorer straight onto the row.
        row.DragOver += (_, e) =>
        {
            e.Effects = DroppedFile(e) is { } f && ModCatalog.Accepts(slot, f) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        row.Drop += (_, e) =>
        {
            if (DroppedFile(e) is { } file)
                Run(() => ModCatalog.Apply(slot, file));
        };
        return row;
    }

    /// <summary>A 44 px tile: the cursor image itself, "Aa" in the chosen font, or a note for sounds.</summary>
    private static FrameworkElement Preview(ModSlot slot, string? current)
    {
        var tile = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        tile.SetResourceReference(Border.BackgroundProperty, current is null ? "Brush.SurfaceAlt" : "Brush.AccentSoft");

        UIElement content = slot.Kind switch
        {
            ModKind.Image when LoadImage(current ?? RobloxOriginal(slot)) is { } image =>
                new Image { Source = image, Width = 32, Height = 32, Stretch = Stretch.Uniform },
            ModKind.Font => FontSample(current),
            ModKind.Sound => new TextBlock { Text = "", FontSize = 18 }.Styled("Text.Icon"),
            _ => new TextBlock { Text = "", FontSize = 18 }.Styled("Text.Icon"),
        };
        if (content is FrameworkElement element)
        {
            element.HorizontalAlignment = HorizontalAlignment.Center;
            element.VerticalAlignment = VerticalAlignment.Center;
        }
        if (content is TextBlock glyph)
            glyph.SetResourceReference(TextBlock.ForegroundProperty, current is null ? "Brush.TextMuted" : "Brush.Accent");
        tile.Child = content;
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
            // Not an image after all (one put in the folder by hand): the row shows the plain icon.
            Logger.Warn("ModsPage::LoadImage", $"{Path.GetFileName(path)}: {ex.Message}");
            return null;
        }
    }

    private static TextBlock FontSample(string? font)
    {
        var sample = new TextBlock { Text = "Aa", FontSize = 18, FontWeight = FontWeights.SemiBold };
        if (font is null)
            return sample;
        try
        {
            // WPF keeps font files open, so it reads a throwaway copy rather than the mod itself.
            string dir = Path.Combine(Paths.Cache, "font-preview", DateTime.UtcNow.Ticks.ToString());
            Directory.CreateDirectory(dir);
            string copy = Path.Combine(dir, "preview" + Path.GetExtension(font));
            File.Copy(font, copy);
            var face = new GlyphTypeface(new Uri(copy));
            string family = face.FamilyNames.Values.FirstOrDefault() ?? "";
            sample.FontFamily = new FontFamily(new Uri(dir + "\\"), "./#" + family);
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

    private async void OnResetAll(object sender, RoutedEventArgs e)
    {
        var (swapped, presets, emoji, count) = ModPresets.CurrentChanges();
        if (count == 0 || !MessageDialog.Ask(_window, count == 1 ? L.T("Reset 1 mod?") : L.F($"Reset {count} mods?"),
                L.T("Roblox's own cursor, sounds, font and emoji come back on the next launch. Files in the Advanced folder stay."), L.T("Reset all"), L.T("Cancel")))
            return;
        Run(() =>
        {
            foreach (var preset in presets) ModPresets.Set(preset, false);
            foreach (var slot in swapped) ModCatalog.Reset(slot);
        });
        if (emoji)
            await ModPresets.SetEmojiAsync(EmojiStyle.Default, App.Http, CancellationToken.None); // only deletes, no download
        Refresh();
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
            MessageDialog.Show(_window, L.T("Couldn't change that mod"), ex.Message);
        }
        Refresh();
    }

    private static string Size(long bytes) => bytes < 1024 * 1024 ? $"{Math.Max(1, bytes / 1024)} KB" : $"{bytes / (1024.0 * 1024):0.#} MB";

    private void OnRefresh(object sender, RoutedEventArgs e) => Refresh();

    private void OnOpenFolder(object sender, RoutedEventArgs e) =>
        Shell.Open(Paths.Modifications, Window.GetWindow(this));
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
