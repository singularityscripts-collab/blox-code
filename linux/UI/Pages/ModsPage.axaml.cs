using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BloxCode.Core;
using BloxCode.Linux.Platform;
using BloxCode.Linux.Runtime;

namespace BloxCode.Linux.UI.Pages;

public sealed record AssetRow(string Path, string Name, string Folder, string SizeText, bool IsModded);

public partial class ModsPage : UserControl
{
    /// <summary>What a screen reader calls a file's bin: a list of them would all be "Remove this mod".</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter RemoveName = new Avalonia.Data.Converters.FuncValueConverter<string?, string>(path => L.F($"Remove {path ?? ""}"));

    private readonly MainWindow _window;
    private List<AssetEntry> _assets = new();
    private Func<AssetEntry, bool> _category = _ => true;

    // Roblox's package has tens of thousands of files: filter once typing pauses, not on every key.
    private readonly DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(220) };

    public ModsPage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);
        RowTexts.ShowPath(FolderPath, Paths.Modifications);
        _searchDelay.Tick += (_, _) =>
        {
            _searchDelay.Stop();
            ShowAssets();
        };
        DetachedFromVisualTree += (_, _) => _searchDelay.Stop();

        foreach (var (label, match) in ApkAssets.Categories)
        {
            var chip = new RadioButton { Content = L.T(label), GroupName = "assetCategory" + GetHashCode(), IsChecked = label == "All" };
            chip.Theme = Res.Theme("Segment");
            chip.IsCheckedChanged += (_, _) =>
            {
                if (chip.IsChecked != true) return;
                _category = match;
                ShowAssets();
            };
            CategoryChips.Children.Add(chip);
        }

        foreach (string tab in ModCatalog.Groups.Select(g => g.Key).Prepend(PresetsTab).Prepend(AllTab).Append(AdvancedTab))
        {
            var segment = new RadioButton { Content = L.T(tab), GroupName = "modTabs" + GetHashCode(), IsChecked = tab == _tab, Theme = Res.Theme("Segment") };
            segment.IsCheckedChanged += (_, _) =>
            {
                if (segment.IsChecked != true) return;
                _tab = tab;
                BuildSlots();
            };
            Tabs.Children.Add(segment);
        }

        // The groups go before what is in the folder.
        int at = Body.Children.IndexOf(AppliedCard);
        foreach (var group in ModCatalog.Groups)
        {
            var rows = new RowsPanel();
            var section = new Section { Title = L.T(group.Key), Content = rows };
            Body.Children.Insert(at++, section);
            _groups.Add((group.Key, section, rows));
        }

        BuildSlots();
        RefreshMods();
        AttachedToVisualTree += async (_, _) => await LoadAssetsAsync();
        if (EmojiBusy)
            _ = FollowEmojiAsync(asked: false);
    }

    // ===== Pick-a-file slots =====

    private const string AllTab = "All", PresetsTab = "Ready-made", AdvancedTab = "Files";   // Translated where they are shown.
    private string _tab = AllTab;
    private readonly List<(string Group, Section Section, RowsPanel Rows)> _groups = new();

    private void BuildSlots()
    {
        BuildPresets();
        PresetsHost.IsVisible = _tab is AllTab or PresetsTab;
        AssetsCard.IsVisible = AppliedCard.IsVisible = _tab is AllTab or AdvancedTab;
        ResetAllButton.IsVisible = ModPresets.CurrentChanges().Count > 0;

        foreach (var (group, section, rows) in _groups)
        {
            section.IsVisible = _tab == AllTab || _tab == group;
            rows.Children.Clear();
            if (!section.IsVisible)
                continue;
            var slots = ModCatalog.Groups.Single(g => g.Key == group).ToList();
            bool alone = slots.Count == 1;
            rows.Margin = new Thickness(0, alone ? -10 : 0, 0, 0);   // Its sentence stands under the title, as a section's does.
            foreach (var slot in slots)
                rows.Children.Add(SlotRow(slot, alone));
            // One file in the group: its buttons go beside the group's title, which already says what it is.
            section.Actions = alone ? SlotButtons(slots[0], ModCatalog.CurrentFile(slots[0])) : null;
        }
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
            Choices(ModPresets.CursorOptions.Select(o => (o.Label, o.Style == cursor, (Action)(() => PresetChange(() => ModPresets.SetCursor(o.Style)))))));

        foreach (var preset in ModPresets.Toggles)
        {
            var toggle = new CheckBox { IsChecked = ModPresets.IsOn(preset), Theme = Res.Theme("Toggle") };
            toggle.IsCheckedChanged += (_, _) => PresetChange(() => ModPresets.Set(preset, toggle.IsChecked == true));
            AddPreset(L.T(preset.Title), L.T(preset.Description), wide: false, toggle);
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

    private void AddPreset(string title, string description, bool wide, Control control)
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
            var segment = new RadioButton { Content = L.T(label), GroupName = group, IsChecked = selected, Theme = Res.Theme("Segment") };
            segment.IsCheckedChanged += (_, _) => { if (segment.IsChecked == true && !selected) pick(); };
            panel.Children.Add(segment);
        }
        return panel;
    }

    private async void PresetChange(Action change)
    {
        try
        {
            change();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Logger.Warn("ModsPage::PresetChange", ex.Message);
            await MessageDialog.ShowAsync(_window, L.T("Couldn't change that"), SafeFile.Explain(ex));
        }
        ApplyToSober();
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

    /// <summary>Shows that the font is coming, and then what came. Only the page that asked applies it and tells what went wrong, so it happens once.</summary>
    private async Task FollowEmojiAsync(bool asked)
    {
        BuildSlots();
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
                    await MessageDialog.ShowAsync(_window, L.T("Couldn't change the emoji font"),
                        ex is OperationCanceledException ? L.T("The download took too long. Check your connection and try again.") : ex is HttpRequestException ? L.T("No connection. Check your internet and try again.") : SafeFile.Explain(ex));
            }
        }
        if (asked)
            ApplyToSober();
        else
        {
            BuildSlots();
            RefreshMods();
        }
    }

    private Flow SlotButtons(ModSlot slot, string? current)
    {
        var buttons = new Flow();
        if (slot.Kind == ModKind.Sound)
        {
            string tip = current is null ? L.T("Play Roblox's sound") : L.T("Play your sound");
            var play = new Button { Width = 36, Height = 36, Padding = new Thickness(), Theme = Res.Theme("Button.Ghost"),
                Content = new IconView { Data = Res.Get<Geometry>("Icon.Play"), Filled = true, Width = 13, Height = 13 } };
            ToolTip.SetTip(play, tip);
            AutomationProperties.SetName(play, $"{tip}: {L.T(slot.Title)}");
            play.Click += async (_, _) => await PlaySoundAsync(slot, current);
            buttons.Children.Add(play);
        }
        var choose = new Button { Content = L.T("Change…"), Theme = Res.Theme("Button.Secondary") };
        ToolTip.SetTip(choose, L.T("Choose a file"));
        AutomationProperties.SetName(choose, L.F($"Choose a file for {L.T(slot.Title)}"));
        choose.Click += async (_, _) => await PickAsync(slot);
        buttons.Children.Add(choose);
        if (current is not null)
        {
            var reset = new Button { Content = L.T("Reset"), Theme = Res.Theme("Button.Ghost") };
            AutomationProperties.SetName(reset, L.F($"Reset {L.T(slot.Title)}"));
            reset.Click += (_, _) => Change(() => ModCatalog.Reset(slot), slot);
            buttons.Children.Add(reset);
        }
        return buttons;
    }

    private Control SlotRow(ModSlot slot, bool alone)
    {
        string? current = ModCatalog.CurrentFile(slot);
        var row = new SettingRow { Title = alone ? "" : L.T(slot.Title), Description = L.T(slot.Description), Picture = Preview(slot, current), Actions = alone ? null : SlotButtons(slot, current) };
        if (current is not null)
        {
            var info = new FileInfo(current);
            row.Status(ModPresets.OwnerOf(slot.Targets[0]) is { } preset
                ? L.F($"In use: {L.T(preset.Title)}")
                : L.F($"Yours, {FormatSize(info.Length)}, changed {info.LastWriteTime:d MMM}"), "Brush.Accent");
        }
        // Sober runs the Android client: say so when its package doesn't have this file at all.
        else if (_assets.Count > 0 && !_assets.Any(a => a.Path == slot.Targets[0]))
            row.Status(L.T("Not in Roblox's Android files, so this may not change anything."), "Brush.Warning");

        RowsPanel.SetWide(row, alone);
        // A file from the file manager can be dropped anywhere on the row, which says so while it is over it.
        row.Background = Brushes.Transparent;
        ToolTip.SetTip(row, L.F($"{slot.FileTypes}. You can drop a file here."));
        DragDrop.SetAllowDrop(row, true);
        void Outline(bool yes) => AdornerLayer.SetAdorner(row, yes ? new FocusRing { IsHitTestVisible = false } : null);
        row.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            bool fits = DroppedFile(e) is { } f && ModCatalog.Accepts(slot, f);
            e.DragEffects = fits ? DragDropEffects.Copy : DragDropEffects.None;
            Outline(fits);
        });
        row.AddHandler(DragDrop.DragLeaveEvent, (_, _) => Outline(false));
        row.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            Outline(false);
            if (DroppedFile(e) is { } file)
                Change(() => ModCatalog.Apply(slot, file), slot);
        });
        return row;
    }

    /// <summary>A 44 px tile with what the slot really looks like: the cursor's image, or "Aa" once there is a font. Otherwise none.</summary>
    private static Control? Preview(ModSlot slot, string? current)
    {
        Control? content = slot.Kind switch
        {
            ModKind.Image when current is not null && LoadBitmap(current) is { } image => new Image { Source = image, Width = 32, Height = 32, Stretch = Stretch.Uniform },
            ModKind.Font when current is not null => new TextBlock { Text = "Aa", FontSize = 20 },
            _ => null,
        };
        if (content is null)
            return null;
        content.HorizontalAlignment = HorizontalAlignment.Center;
        content.VerticalAlignment = VerticalAlignment.Center;
        var tile = new StyleBox { Width = 44, Height = 44, VerticalAlignment = VerticalAlignment.Top, Child = content };
        Res.BindBrush(tile, StyleBox.BackgroundProperty, "Brush.SurfaceAlt");
        return tile;
    }

    private static Bitmap? LoadBitmap(string path)
    {
        try
        {
            // Read into memory first so the mod file isn't held open.
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            return new Bitmap(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Plays the slot's sound (the custom one, or Roblox's own out of the APK) with whatever player
    /// the desktop has: PipeWire, PulseAudio or ffplay.
    /// </summary>
    private async Task PlaySoundAsync(ModSlot slot, string? current)
    {
        string? file = current;
        if (file is null)
        {
            if (ApkAssets.FindApk() is not { } apk)
            {
                await MessageDialog.ShowAsync(_window, L.T("Nothing to play yet"), L.T("Roblox's own sounds show up here after Sober has run once."));
                return;
            }
            file = Path.Combine(Paths.Cache, "sound-preview", Path.GetFileName(slot.Targets[0]));
            try { await Task.Run(() => ApkAssets.Extract(apk, slot.Targets[0], file)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                await MessageDialog.ShowAsync(_window, L.T("Couldn't read Roblox's sound"), SafeFile.Explain(ex));
                return;
            }
        }

        bool started = Proc.Which("pw-play") is { } pw ? Proc.Detach(pw, file)
            : Proc.Which("paplay") is { } pa ? Proc.Detach(pa, file)
            : Proc.Which("ffplay") is { } ff && Proc.Detach(ff, "-nodisp", "-autoexit", "-loglevel", "quiet", file);
        if (!started)
            await MessageDialog.ShowAsync(_window, L.T("No sound player found"), L.T("Blox Code plays previews with pw-play, paplay or ffplay; none of them is installed."));
    }

    private async void OnResetAll(object? sender, RoutedEventArgs e)
    {
        var (swapped, presets, emoji, count) = ModPresets.CurrentChanges();
        if (count == 0 || !await MessageDialog.AskAsync(_window, count == 1 ? L.T("Reset 1 mod?") : L.F($"Reset {count} mods?"),
                L.T("Roblox's own cursor, sounds, font and emoji come back. Files you added yourself stay."), L.T("Reset all"), L.T("Cancel")))
            return;
        // Passing the font slot (when it's among them) makes Change refresh the font families too.
        Change(() =>
        {
            foreach (var preset in presets) ModPresets.Set(preset, false);
            foreach (var slot in swapped) ModCatalog.Reset(slot);
            if (emoji) ModPresets.SetEmojiAsync(EmojiStyle.Default, App.Http, CancellationToken.None).GetAwaiter().GetResult(); // only deletes: nothing to wait for
        }, swapped.FirstOrDefault(s => s.Kind == ModKind.Font));
    }

    private static string? DroppedFile(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles() is [var item] && item.TryGetLocalPath() is { } path && File.Exists(path) ? path : null;

    private async Task PickAsync(ModSlot slot)
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null || !storage.CanOpen)
        {
            await MessageDialog.ShowAsync(_window, L.T("No file picker here"),
                L.F($"Copy your file to this path instead, then come back:\n\n{Path.Combine(Paths.Modifications, slot.Targets[0])}"));
            return;
        }

        IReadOnlyList<IStorageFile> files;
        try
        {
            files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = L.F($"Choose a file for {L.T(slot.Title)}"),
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType(slot.FileTypes) { Patterns = slot.Extensions.Select(x => "*" + x).ToArray() } },
            });
        }
        catch (Exception ex)
        {
            // The system's own picker, over D-Bus, not answering.
            Logger.Warn("ModsPage::Pick", ex.Message);
            await MessageDialog.ShowAsync(_window, L.T("Couldn't change that mod"), SafeFile.Explain(ex));
            return;
        }
        if (files.Count == 0)
            return;

        // Portals can hand back a document without a local path: copy it out first.
        string? local = files[0].TryGetLocalPath();
        string? temp = null;
        if (local is null)
        {
            temp = Path.Combine(Paths.Cache, "picked" + Path.GetExtension(files[0].Name));
            try
            {
                Directory.CreateDirectory(Paths.Cache);
                await using (var source = await files[0].OpenReadAsync())
                await using (var output = File.Create(temp))
                    await source.CopyToAsync(output);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.Warn("ModsPage::Pick", ex.Message);
                await MessageDialog.ShowAsync(_window, L.T("Couldn't change that mod"), SafeFile.Explain(ex));
                return;
            }
            local = temp;
        }
        Change(() => ModCatalog.Apply(slot, local), slot);
        if (temp is not null)
            try { File.Delete(temp); } catch (IOException) { }
    }

    private async void Change(Action change, ModSlot? slot)
    {
        try
        {
            change();
            if (slot?.Kind == ModKind.Font)
                ApkAssets.RefreshCustomFont();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Logger.Warn("ModsPage::Change", ex.Message);
            await MessageDialog.ShowAsync(_window, L.T("Couldn't change that mod"), SafeFile.Explain(ex));
        }
        ApplyToSober();
    }

    // ===== Roblox's files =====

    private async Task LoadAssetsAsync()
    {
        AssetsCard.Description = L.T("Reading Roblox's files…");
        try
        {
            var (apk, assets) = await Task.Run(() =>
            {
                string? found = ApkAssets.FindApk();
                return (found, found is null ? new List<AssetEntry>() : ApkAssets.List(found));
            });
            _assets = assets;
            AssetsCard.Description = apk is null
                ? L.T("Roblox's files show up here after Sober has run once (it downloads Roblox on first start).")
                : L.F($"{assets.Count:N0} files in Roblox's package.");
        }
        catch (Exception ex)
        {
            Logger.Error("ModsPage::LoadAssets", ex);
            _assets = new();
            AssetsCard.Description = L.F($"Couldn't read Roblox's package: {SafeFile.Explain(ex)}");
        }
        AssetsBody.IsVisible = _assets.Count > 0;
        ShowAssets();
        BuildSlots();
    }

    private void ShowAssets()
    {
        string query = (AssetSearch.Text ?? "").Trim();
        var modded = ModSync.ListMods().ToHashSet(StringComparer.Ordinal);
        string? selected = (AssetList.SelectedItem as AssetRow)?.Path;

        var rows = _assets
            .Where(a => _category(a) && (query.Length == 0 || a.Path.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .Select(a => new AssetRow(a.Path, a.Name, a.Folder, FormatSize(a.Size), modded.Contains(a.Path)))
            .ToList();
        AssetList.ItemsSource = rows;
        AssetList.SelectedItem = rows.FirstOrDefault(r => r.Path == selected);
        UpdateSelection();
    }

    private static string FormatSize(long bytes) =>
        bytes >= 1048576 ? $"{bytes / 1048576.0:0.0} MB" : bytes >= 1024 ? $"{bytes / 1024.0:0} KB" : $"{bytes} B";

    private void UpdateSelection()
    {
        var row = AssetList.SelectedItem as AssetRow;
        ReplaceButton.IsEnabled = row is not null;
        RestoreButton.IsEnabled = row is { IsModded: true };
        SelectedRow.Title = row?.Name ?? L.T("Pick a file to change it");
        SelectedRow.Description = row?.Folder ?? "";
    }

    private void OnAssetSelected(object? sender, SelectionChangedEventArgs e) => UpdateSelection();

    private void OnAssetSearch(object? sender, TextChangedEventArgs e)
    {
        _searchDelay.Stop();
        _searchDelay.Start();
    }

    private async void OnReloadAssets(object? sender, RoutedEventArgs e) => await LoadAssetsAsync();

    private async void OnReplace(object? sender, RoutedEventArgs e)
    {
        if (AssetList.SelectedItem is not AssetRow row)
            return;

        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null || !storage.CanOpen)
        {
            await MessageDialog.ShowAsync(_window, L.T("No file picker here"),
                L.F($"Copy your file to this path instead (same name), then come back:\n\n{Path.Combine(Paths.Modifications, row.Path)}"));
            return;
        }

        try
        {
            string extension = Path.GetExtension(row.Path);
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = L.F($"Replace {row.Name}"),
                AllowMultiple = false,
                FileTypeFilter = extension.Length > 0
                    ? new[] { new FilePickerFileType(L.F($"{extension} files")) { Patterns = new[] { "*" + extension } }, FilePickerFileTypes.All }
                    : new[] { FilePickerFileTypes.All },
            });
            if (files.Count == 0)
                return;

            string target = Path.Combine(Paths.Modifications, row.Path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using (var source = await files[0].OpenReadAsync())
            await using (var output = File.Create(target + ".bloxcode-tmp"))
                await source.CopyToAsync(output);
            File.Move(target + ".bloxcode-tmp", target, overwrite: true);

            if (!string.Equals(Path.GetExtension(files[0].Name), extension, StringComparison.OrdinalIgnoreCase))
                Logger.Warn("ModsPage::Replace", $"{files[0].Name} replaces {row.Path} with a different file type");
            Logger.Info("ModsPage::Replace", $"{files[0].Name} -> {row.Path}");
        }
        catch (Exception ex)
        {
            Logger.Error("ModsPage::Replace", ex);
            await MessageDialog.ShowAsync(_window, L.T("Couldn't add that mod"), SafeFile.Explain(ex));
            return;
        }

        ApplyToSober();
    }

    private async void OnRestoreSelected(object? sender, RoutedEventArgs e)
    {
        if (AssetList.SelectedItem is AssetRow { IsModded: true } row)
            await RemoveModAsync(row.Path);
    }

    // ===== Applied mods =====

    private void RefreshMods()
    {
        var mods = ModSync.ListMods();
        ModList.ItemsSource = mods;
        EmptyText.IsVisible = mods.Count == 0;
        RemoveAllButton.IsVisible = mods.Count > 0;
        AppliedCard.Title = mods.Count == 0 ? L.T("Your files") : L.F($"Your files ({mods.Count})");
    }

    /// <summary>Pushes the Modifications folder into Sober now, so a plain Sober start has the mods too.</summary>
    private void ApplyToSober()
    {
        try
        {
            var result = ModSync.Sync();
            SyncText.Text = result.Failed.Count > 0
                ? (result.Failed.Count == 1 ? L.T("1 file couldn't be copied into Sober (is Roblox open?).") : L.F($"{result.Failed.Count} files couldn't be copied into Sober (is Roblox open?)."))
                    + " " + L.T("Blox Code retries on the next launch.")
                : L.T("Applied to Sober. Restart Roblox if it's open.");
        }
        catch (Exception ex)
        {
            Logger.Error("ModsPage::ApplyToSober", ex);
            SyncText.Text = L.F($"Couldn't apply to Sober yet: {SafeFile.Explain(ex)}");
        }
        SyncText.IsVisible = true;
        RefreshMods();
        ShowAssets();
        BuildSlots();
    }

    private async Task RemoveModAsync(string rel)
    {
        string name = rel[(rel.LastIndexOf('/') + 1)..];
        if (!await MessageDialog.AskAsync(_window, L.F($"Remove {name}?"), L.T("Your file is deleted from the Modifications folder. If Roblox has one of its own there, it comes back."),
                L.T("Remove"), L.T("Cancel"), danger: true))
            return;
        try
        {
            string file = Path.Combine(Paths.Modifications, rel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(file))
                File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await MessageDialog.ShowAsync(_window, L.T("Couldn't remove that mod"), SafeFile.Explain(ex));
            return;
        }
        ApplyToSober();
    }

    private async void OnRemoveMod(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string rel })
            await RemoveModAsync(rel);
    }

    private async void OnRemoveAll(object? sender, RoutedEventArgs e)
    {
        var mods = ModSync.ListMods();
        if (mods.Count == 0 || !await MessageDialog.AskAsync(_window, mods.Count == 1 ? L.T("Remove the mod you have?") : L.F($"Remove all {mods.Count} mods?"),
                L.T("Your files are deleted from the Modifications folder and Roblox's originals come back."), L.T("Remove all"), L.T("Cancel"), danger: true))
            return;

        Exception? problem = null;
        foreach (string rel in mods)
        {
            try { File.Delete(Path.Combine(Paths.Modifications, rel.Replace('/', Path.DirectorySeparatorChar))); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.Warn("ModsPage::RemoveAll", $"{rel}: {ex.Message}");
                problem ??= ex;
            }
        }
        ApplyToSober();
        if (problem is not null)
            await MessageDialog.ShowAsync(_window, L.T("Some files couldn't be removed"), SafeFile.Explain(problem));
    }

    private void OnOpenFolder(object? sender, RoutedEventArgs e) => Shell.Open(Paths.Modifications, _window);
}
