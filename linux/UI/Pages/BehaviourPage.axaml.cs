using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using BloxCode.Core;
using BloxCode.Linux.Platform;

namespace BloxCode.Linux.UI.Pages;

public partial class BehaviourPage : UserControl
{
    private readonly MainWindow _window;
    private bool _syncing = true;

    public BehaviourPage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);
        ConfirmLaunches.IsChecked = Store.Settings.ConfirmLaunches;
        AutoUpdate.IsChecked = Store.Settings.AutoUpdate;
        Location.IsChecked = Store.Settings.ShowServerLocation;
        Remember.IsChecked = Store.Settings.RememberGames;
        CheckNowButton.IsEnabled = Updater.IsConfigured;
        _syncing = false;
        UpdateRow.Description = L.F($"This is version {Updater.Current}.");
        RefreshHistory();
        _ = RefreshInstallAsync();
    }

    private async Task RefreshInstallAsync()
    {
        bool installed = DesktopIntegration.IsInstalled;
        ReinstallButton.Content = installed ? L.T("Reinstall") : L.T("Install");
        ReinstallButton.IsEnabled = DesktopIntegration.CanInstall;
        UninstallButton.IsEnabled = installed;
        RegisterButton.IsEnabled = false;
        if (!installed)
        {
            InstallRow.Description = DesktopIntegration.CanInstall
                ? L.T("Not installed. Installing copies this AppImage to ~/.local/bin/bloxcode and adds the menu entry.")
                : L.T("This is a build folder, not the AppImage; install from BloxCode-x86_64.AppImage.");
            return;
        }
        InstallRow.Description = L.F($"Installed at {Paths.Application}, with a menu entry.");
        try
        {
            // The desktop is asked: Sober, or another program, may have taken the links.
            bool ours = await DesktopIntegration.IsDefaultAsync();
            InstallRow.Description = ours
                ? L.F($"Installed at {Paths.Application}, with a menu entry. Roblox links open here.")
                : L.F($"Installed at {Paths.Application}, with a menu entry. Something else opens Roblox links.");
            RegisterButton.IsEnabled = !ours;
        }
        catch (Exception ex)
        {
            Logger.Warn("BehaviourPage::RefreshInstall", ex.Message);
            RegisterButton.IsEnabled = true;
        }
    }

    /// <summary>With no game remembered there is nothing to clear, and after clearing the button says that it did.</summary>
    private void RefreshHistory(bool cleared = false)
    {
        ClearHistoryButton.IsEnabled = !cleared && GameHistory.Load().Count > 0;
        ClearHistoryButton.Content = cleared ? L.T("Cleared") : L.T("Clear");
        AutomationProperties.SetName(ClearHistoryButton, cleared ? L.T("Cleared") : L.T("Clear the game history"));
    }

    private void OnToggle(object? sender, RoutedEventArgs e)
    {
        if (_syncing)
            return;
        Store.Settings.ConfirmLaunches = ConfirmLaunches.IsChecked == true;
        Store.Settings.AutoUpdate = AutoUpdate.IsChecked == true;
        Store.Settings.ShowServerLocation = Location.IsChecked == true;
        Store.Settings.RememberGames = Remember.IsChecked == true;
        Store.SaveSettings();
    }

    private async void OnClearHistory(object? sender, RoutedEventArgs e)
    {
        if (await MessageDialog.AskAsync(_window, L.T("Clear your game history?"), L.T("Your recent games and all your play time, in Stats too, are erased. This can't be undone."), L.T("Clear"), L.T("Cancel"), danger: true))
        {
            bool cleared = GameHistory.Clear();
            RefreshHistory(cleared);
            if (!cleared)
                await MessageDialog.ShowAsync(_window, L.T("Couldn't clear the history"), L.T("Another program is using the file, or it can't be changed. Try again in a moment."));
        }
    }

    private async void OnCheckNow(object? sender, RoutedEventArgs e)
    {
        CheckNowButton.IsEnabled = false;
        UpdateRow.Description = L.T("Checking…");
        try
        {
            var update = await Updater.CheckAsync(App.Http, TimeSpan.FromSeconds(15), CancellationToken.None);
            if (update is null)
            {
                UpdateRow.Description = L.F($"You're on the latest version (v{Updater.Current}).");
            }
            else if (!Paths.IsRunningInstalled)
            {
                UpdateRow.Description = L.F($"v{update.Version} is out. Install Blox Code first; the installed copy updates itself.");
            }
            else if (await MessageDialog.AskAsync(_window, L.F($"Update to v{update.Version}?"), L.T("Blox Code downloads the new AppImage, replaces itself and opens the menu again."), L.T("Update"), L.T("Later")))
            {
                App.Show(LaunchWindow.ForUpdate(update, new[] { "-menu" }));
                _window.Close();
                return;
            }
            else
            {
                UpdateRow.Description = L.F($"v{update.Version} is available. It installs by itself the next time Blox Code opens.");
            }
        }
        catch (Exception ex)
        {
            Logger.Warn("BehaviourPage::CheckNow", ex.Message);
            UpdateRow.Description = L.F($"Couldn't check. {Updater.Explain(ex)}");
        }
        Motion.Say(UpdateRow);
        CheckNowButton.IsEnabled = true;
    }

    private async void OnRegister(object? sender, RoutedEventArgs e)
    {
        try
        {
            await DesktopIntegration.RegisterSchemesAsync();
            await MessageDialog.ShowAsync(_window, L.T("Done"), L.T("Roblox links open here now."));
        }
        catch (Exception ex)
        {
            Logger.Error("BehaviourPage::Register", ex);
            await MessageDialog.ShowAsync(_window, L.T("Couldn't finish"), SafeFile.Explain(ex));
        }
        await RefreshInstallAsync();
    }

    private async void OnReinstall(object? sender, RoutedEventArgs e)
    {
        try
        {
            await DesktopIntegration.InstallAsync(App.Icon);
            await MessageDialog.ShowAsync(_window, L.T("Installed"), L.T("The menu entry, icon and link handler are in place."));
        }
        catch (Exception ex)
        {
            Logger.Error("BehaviourPage::Reinstall", ex);
            await MessageDialog.ShowAsync(_window, L.T("Couldn't finish"), SafeFile.Explain(ex));
        }
        await RefreshInstallAsync();
        _window.RefreshFooter();
    }

    private async void OnUninstall(object? sender, RoutedEventArgs e)
    {
        if (!await MessageDialog.AskAsync(_window, L.T("Uninstall Blox Code?"),
                DesktopIntegration.UninstallWarning,
                L.T("Uninstall"), L.T("Cancel"), danger: true))
            return;

        try
        {
            await DesktopIntegration.UninstallAsync();
        }
        catch (Exception ex)
        {
            Logger.Error("BehaviourPage::Uninstall", ex);
        }
        await MessageDialog.ShowAsync(_window, L.T("Uninstalled"), L.T("Blox Code is gone. Thanks for playing with Bit!"));
        App.Exit();
    }

    private async void OnBackup(object? sender, RoutedEventArgs e)
    {
        BackupButton.IsEnabled = RestoreButton.IsEnabled = false;
        try
        {
            Store.SaveSettings();
            bool personal = await MessageDialog.AskAsync(_window, L.T("Take your games and notes too?"), L.T("Your play time, game notes and timers can go in the file. Leave them out if you're giving it to someone else."), L.T("Take everything"), L.T("Only the setup"));
            if (await Files.SaveAsync(_window, L.T("Save your setup"), Backup.SuggestedName, "Zip", path => Backup.WriteAsync(path, personal)) is { } name)
            {
                BackupRow.Description = L.F($"Saved to {name}.");
                Motion.Say(BackupRow);
            }
        }
        catch (Exception ex)
        {
            Logger.Error("BehaviourPage::Backup", ex);
            await MessageDialog.ShowAsync(_window, L.T("Couldn't save the backup"), SafeFile.Explain(ex));
        }
        BackupButton.IsEnabled = RestoreButton.IsEnabled = true;
    }

    private async void OnRestore(object? sender, RoutedEventArgs e)
    {
        BackupButton.IsEnabled = RestoreButton.IsEnabled = false;
        try
        {
            await Files.OpenAsync(_window, L.T("A backup made by Blox Code"), "Zip", new[] { "*.zip" }, async (path, _) =>
            {
                if (!await MessageDialog.AskAsync(_window, L.T("Restore this backup?"), L.T("Its settings, Fast Flags, profiles and pinned games replace the ones you have now, and its mod files replace yours of the same name. A copy of how things are now is kept."), L.T("Restore"), L.T("Cancel")))
                    return;
                bool portuguese = L.IsPortuguese;
                var result = await Backup.RestoreAsync(path);
                SystemLanguage.Use(Store.Settings.Language);
                bool remade = ThemeManager.Apply(Store.Settings.Theme) || portuguese != L.IsPortuguese;
                await MessageDialog.ShowAsync(_window, L.T("Setup restored"), L.F($"{result.Settings} settings, {result.Flags} Fast Flags and {result.Mods} mod files are back.")
                    + (result.Visits + result.Notes > 0 ? L.T(" Your play time and game notes came too.") : "")
                    + (result.SkippedFlags > 0 ? L.F($" {result.SkippedFlags} invalid flags were left out.") : "")
                    + (result.SkippedMods > 0 ? L.F($" {result.SkippedMods} files that aren't safe as mods were left out.") : "")
                    + L.F($"\n\nHow things were before: {Backup.BeforeRestore}"));
                // A fresh page: this one's switches still show, and would save, what was set before.
                if (remade)
                    _window.Reopen("Behaviour");
                else
                {
                    _window.RefreshMascots();
                    _window.RefreshFooter();
                    _window.ShowPage(new BehaviourPage(_window));
                }
            });
        }
        catch (Exception ex)
        {
            Logger.Error("BehaviourPage::Restore", ex);
            await MessageDialog.ShowAsync(_window, L.T("Couldn't restore the backup"), SafeFile.Explain(ex));
        }
        BackupButton.IsEnabled = RestoreButton.IsEnabled = true;
    }

    private async void OnExportDiagnostics(object? sender, RoutedEventArgs e)
    {
        ReportButton.IsEnabled = false;   // Flatpak takes its time, and a second zip would be the same.
        ReportRow.Description = L.T("Collecting…");
        try
        {
            string path = await Diagnostics.ExportAsync();
            ReportRow.Description = L.F($"Saved {path}");
            Shell.Open(Path.GetDirectoryName(path)!, _window);
        }
        catch (Exception ex)
        {
            Logger.Error("BehaviourPage::ExportDiagnostics", ex);
            ReportRow.Description = L.F($"Couldn't export: {SafeFile.Explain(ex)}");
        }
        Motion.Say(ReportRow);
        ReportButton.IsEnabled = true;
    }

    private void OnOpenLogs(object? sender, RoutedEventArgs e) => Shell.Open(Paths.Logs, _window);
}
