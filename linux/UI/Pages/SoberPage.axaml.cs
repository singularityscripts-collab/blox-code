using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Interactivity;
using BloxCode.Core;
using BloxCode.Linux.Runtime;

namespace BloxCode.Linux.UI.Pages;

/// <summary>Sober's own options with plain explanations, written into its config.json.</summary>
public partial class SoberPage : UserControl
{
    private static readonly (string Label, string Value)[] GraphicsModes =
        { (L.K("Quality"), "quality"), (L.K("Balanced"), "balanced"), (L.K("Performance"), "performance") };

    private readonly MainWindow _window;
    private readonly List<(CheckBox Box, bool Default)> _toggles;
    private bool _syncing;

    public SoberPage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);
        RowTexts.ShowPath(ConfigPath, Sober.ConfigFile);

        var defaults = SoberConfig.Defaults();
        _toggles = new[] { UseOpenGl, HiDpi, GameMode, CloseOnLeave, ServerLocation, Discord, DiscordJoin, Gamepad }
            .Select(box => (box, SoberConfig.GetBool(defaults, (string)box.Tag!, false)))
            .ToList();

        foreach (var (box, _) in _toggles)
            box.IsCheckedChanged += (_, _) =>
            {
                if (!_syncing)
                    Save(root => root[(string)box.Tag!] = box.IsChecked == true);
            };

        foreach (var (label, value) in GraphicsModes)
        {
            var segment = new RadioButton { Content = L.T(label), GroupName = "graphics" + GetHashCode(), Tag = value };
            segment.Theme = Res.Theme("Segment");
            segment.IsCheckedChanged += (_, _) =>
            {
                if (!_syncing && segment.IsChecked == true)
                    Save(root => root["graphics_optimization_mode"] = value);
            };
            GraphicsSegments.Children.Add(segment);
        }

        Load();
    }

    private void Load()
    {
        JsonObject root;
        try
        {
            root = SoberConfig.Load();
            ErrorSection.IsVisible = false;
            GraphicsOptions.IsEnabled = PlayOptions.IsEnabled = true;
        }
        catch (SoberConfigException ex)
        {
            ErrorCard.Description = ex.Message;
            ErrorSection.IsVisible = true;
            GraphicsOptions.IsEnabled = PlayOptions.IsEnabled = false;
            root = SoberConfig.Defaults();
        }

        _syncing = true;
        foreach (var (box, fallback) in _toggles)
            box.IsChecked = SoberConfig.GetBool(root, (string)box.Tag!, fallback);

        string mode = SoberConfig.GetString(root, "graphics_optimization_mode", "balanced");
        foreach (var segment in GraphicsSegments.Children.OfType<RadioButton>())
            segment.IsChecked = (string?)segment.Tag == mode;
        _syncing = false;

        RestoreButton.IsEnabled = SoberConfig.HasBackup;
        RestoreRow.Description = SoberConfig.HasBackup
            ? L.T("Restore brings back what Sober had before Blox Code first changed it. Your Fast Flags are written again on the next launch.")
            : L.T("Blox Code hasn't changed them yet. Reset lets Sober make its defaults again.");
    }

    private void Save(Action<JsonObject> edit)
    {
        try
        {
            SoberConfig.Update(edit);
            _window.Say(Sober.IsRunning ? L.T("Saved. Sober is open: restart it to see the change.") : L.T("Saved. It counts the next time Roblox opens."));
        }
        catch (Exception ex)
        {
            Logger.Error("SoberPage::Save", ex);
            ErrorCard.Description = SafeFile.Explain(ex);
            ErrorSection.IsVisible = true;
        }
    }

    private async void OnRestore(object? sender, RoutedEventArgs e)
    {
        if (!await MessageDialog.AskAsync(_window, L.T("Restore Sober's settings?"), L.T("Sober's config.json goes back to how it was before Blox Code changed it."), L.T("Restore"), L.T("Cancel")))
            return;
        await Guard(SoberConfig.RestoreBackup);
        Load();
    }

    private async void OnReset(object? sender, RoutedEventArgs e)
    {
        if (!await MessageDialog.AskAsync(_window, L.T("Reset Sober to defaults?"),
                L.T("Sober's config.json is deleted (Blox Code keeps a copy) and Sober recreates its defaults. Your Fast Flags stay in Blox Code and are written again on the next launch."),
                L.T("Reset"), L.T("Cancel"), danger: true))
            return;
        await Guard(SoberConfig.Reset);
        Load();
    }

    private async void OnClearOverlay(object? sender, RoutedEventArgs e)
    {
        if (!await MessageDialog.AskAsync(_window, L.T("Take the mods out of Sober?"),
                L.T("Roblox's original files come back. Your mods stay in Blox Code's Modifications folder and are applied again on the next launch through Blox Code; remove them on the Mods page to keep them out."),
                L.T("Take them out"), L.T("Cancel"), danger: true))
            return;
        await Guard(() => ModSync.RemoveAllFromSober());
        _window.Say(L.T("Blox Code's mods are out of Sober."));
    }

    private async Task Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Logger.Error("SoberPage", ex);
            await MessageDialog.ShowAsync(_window, L.T("Couldn't finish"), SafeFile.Explain(ex));
        }
    }

    private async void OnOpenSoberSettings(object? sender, RoutedEventArgs e)
    {
        if (!Sober.OpenOwnSettings())
            await MessageDialog.ShowAsync(_window, L.T("Couldn't open Sober"), L.T("Sober or Flatpak isn't installed. The Home page shows how to install it."));
    }
}
