using System.Windows;
using System.Windows.Controls;
using BloxCode.Core;

namespace BloxCode.UI.Pages;

public partial class BehaviourPage : UserControl
{
    private readonly MainWindow _window;
    private readonly bool _ready;

    public BehaviourPage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);

        ChannelBox.Text = Store.Settings.Channel == Deployment.DefaultChannel ? "" : Store.Settings.Channel;
        Cleanup.IsChecked = Store.Settings.CleanupOldVersions;
        PrefetchToggle.IsChecked = Store.Settings.PrefetchUpdates;
        Confirm.IsChecked = Store.Settings.ConfirmLaunches;
        AutoUpdate.IsChecked = Store.Settings.AutoUpdate;
        Discord.IsChecked = Store.Settings.DiscordRichPresence && ActivityWatcher.DiscordAvailable;
        DiscordJoin.IsChecked = Store.Settings.DiscordJoinButton;
        Location.IsChecked = Store.Settings.ShowServerLocation;
        Remember.IsChecked = Store.Settings.RememberGames;
        Multi.IsChecked = Store.Settings.MultiInstance;
        RefreshMulti();
        PinBox.Text = Store.Settings.PinnedVersion ?? "";
        RefreshPin();
        _ = MeasureCleanupAsync();
        Discord.IsEnabled = ActivityWatcher.DiscordAvailable;
        if (!ActivityWatcher.DiscordAvailable)
            DiscordRow.Description = L.T("This build has no Discord app (set DiscordAppId in Directory.Build.props).");
        RefreshDiscordJoin();
        RefreshUpdateStatus();
        RefreshReinstall();
        RefreshHistory();
        RefreshHandler();
        RefreshImport();
        RefreshIntegrations();
        BuildBreakSegments();
        _ready = true;
    }

    private void BuildBreakSegments()
    {
        foreach (var (label, minutes) in new[] { (L.T("Off"), 0), ("1 h", 60), (L.T("1.5 h"), 90), ("2 h", 120) })
        {
            var segment = new RadioButton { Content = label, GroupName = "break" + GetHashCode(), IsChecked = Store.Settings.BreakReminderMinutes == minutes };
            segment.SetResourceReference(StyleProperty, "Segment");
            segment.Checked += (_, _) =>
            {
                if (!_ready) return;
                Store.Settings.BreakReminderMinutes = minutes;
                Store.SaveSettings();
            };
            BreakSegments.Children.Add(segment);
        }
    }

    /// <summary>One row per program: its name, a "close with Roblox" switch and a remove button.</summary>
    private void RefreshIntegrations()
    {
        IntegrationList.Children.Clear();
        foreach (var app in Store.Settings.Integrations.ToList())
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var remove = new Button { Content = L.T("Remove"), Margin = new Thickness(4, 0, -16, 0) }.Styled("Button.Ghost");
            System.Windows.Automation.AutomationProperties.SetName(remove, L.F($"Remove {app.Name}"));
            remove.Click += (_, _) =>
            {
                Store.Settings.Integrations.Remove(app);
                Store.SaveSettings();
                RefreshIntegrations();
            };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);

            var close = new CheckBox { IsChecked = app.CloseWithRoblox, ToolTip = L.T("Close it when the last Roblox window closes"), Margin = new Thickness(8, 0, 0, 0) };
            close.SetResourceReference(StyleProperty, "Toggle");
            System.Windows.Automation.AutomationProperties.SetName(close, L.F($"Close {app.Name} with Roblox"));
            void SetClose(bool value)
            {
                app.CloseWithRoblox = value;
                Store.SaveSettings();
            }
            close.Checked += (_, _) => SetClose(true);
            close.Unchecked += (_, _) => SetClose(false);
            DockPanel.SetDock(close, Dock.Right);
            row.Children.Add(close);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = app.Name }.Styled("Text.H2"));
            var path = new TextBlock { Text = File.Exists(app.Path) ? app.Path : L.F($"{app.Path} (not found)"), TextTrimming = TextTrimming.CharacterEllipsis };
            path.SetResourceReference(StyleProperty, "Text.Mono");
            text.Children.Add(path);
            row.Children.Add(text);
            IntegrationList.Children.Add(row);
        }
    }

    private void OnAddIntegration(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = L.T("Programs (*.exe)|*.exe"), Title = L.T("A program to open with Roblox") };
        if (dialog.ShowDialog(_window) != true)
            return;
        if (Store.Settings.Integrations.FirstOrDefault(i => string.Equals(i.Path, dialog.FileName, StringComparison.OrdinalIgnoreCase)) is { } listed)
        {
            MessageDialog.Show(_window, L.T("It's on the list already"), L.F($"{listed.Name} already opens with Roblox."));
            return;
        }
        string name = System.Diagnostics.FileVersionInfo.GetVersionInfo(dialog.FileName).FileDescription is { Length: > 0 } description
            ? description
            : Path.GetFileNameWithoutExtension(dialog.FileName);
        Store.Settings.Integrations.Add(new Integration { Name = name, Path = dialog.FileName });
        Store.SaveSettings();
        RefreshIntegrations();
    }

    private void RefreshImport()
    {
        ImportButtons.Children.Clear();
        var found = LauncherImport.Find();
        ImportRow.Description = found.Count == 0
            ? L.T("Corestrap (once Bloxstrap), Fishstrap, Voidstrap or Froststrap: none found on this PC.")
            : string.Join("; ", found.Select(s => s.Flags + s.Mods == 0
                ? L.F($"{s.Name}: only its settings")
                : L.F($"{s.Name}: {s.Flags} flags, {s.Mods} mod files")));
        foreach (var source in found)
        {
            var button = new Button { Content = L.F($"From {source.Name}"), };
            button.SetResourceReference(StyleProperty, "Button.Secondary");
            button.Click += (_, _) =>
            {
                // A fresh page: this one's switches still show, and would save, what was set before.
                if (RunImport(_window, source))
                    _window.ShowPage(new BehaviourPage(_window));
            };
            ImportButtons.Children.Add(button);
        }
    }

    /// <summary>Asks, imports one launcher's flags, mods and preferences, and says what came over.</summary>
    public static bool RunImport(Window owner, ImportSource source)
    {
        if (!MessageDialog.Ask(owner, L.F($"Import from {source.Name}?"),
                L.F($"Its Fast Flags become a profile called \"{LauncherImport.ProfileName(source)}\" (and your flags, if you have none yet), its mod files are copied where you have none, and Discord, server location and launch confirmation follow its settings. {source.Name} itself isn't changed."),
                L.T("Import"), L.T("Cancel")))
            return false;
        try
        {
            var result = LauncherImport.Import(source);
            Store.State.ImportOffered = true;
            Store.SaveState();
            MessageDialog.Show(owner, L.F($"Imported from {source.Name}"),
                L.F($"{result.Flags} Fast Flags") + (result.SkippedFlags > 0 ? L.F($" ({result.SkippedFlags} invalid left out)") : "")
                + L.F($", {result.Mods} mod files and {result.Settings} settings."));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Error("BehaviourPage::RunImport", ex);
            MessageDialog.Show(owner, L.T("Couldn't finish the import"), SafeFile.Explain(ex));
            return false;
        }
    }

    private async void OnBackup(object sender, RoutedEventArgs e)
    {
        bool personal = MessageDialog.Ask(_window, L.T("Take your games and notes too?"), L.T("Your play time, game notes and timers can go in the file. Leave them out if you're giving it to someone else."), L.T("Take everything"), L.T("Only the setup"));
        var dialog = new Microsoft.Win32.SaveFileDialog { Title = L.T("Save your setup"), FileName = Backup.SuggestedName, InitialDirectory = Paths.Desktop, Filter = "Zip (*.zip)|*.zip" };
        if (dialog.ShowDialog(_window) != true)
            return;
        BackupButton.IsEnabled = RestoreButton.IsEnabled = false;
        try
        {
            Store.SaveSettings();
            await Backup.WriteAsync(dialog.FileName, personal);
            BackupRow.Description = L.F($"Saved to {Path.GetFileName(dialog.FileName)}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Logger.Error("BehaviourPage::Backup", ex);
            MessageDialog.Show(_window, L.T("Couldn't save the backup"), SafeFile.Explain(ex));
        }
        BackupButton.IsEnabled = RestoreButton.IsEnabled = true;
    }

    private async void OnRestore(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = L.T("A backup made by Blox Code"), InitialDirectory = Paths.Desktop, Filter = "Zip (*.zip)|*.zip" };
        if (dialog.ShowDialog(_window) != true
            || !MessageDialog.Ask(_window, L.T("Restore this backup?"), L.T("Its settings, Fast Flags, profiles and pinned games replace the ones you have now, and its mod files replace yours of the same name. A copy of how things are now is kept."), L.T("Restore"), L.T("Cancel")))
            return;
        BackupButton.IsEnabled = RestoreButton.IsEnabled = false;
        try
        {
            var result = await Backup.RestoreAsync(dialog.FileName);
            bool portuguese = L.IsPortuguese;
            L.Use(Store.Settings.Language);
            bool restyled = ThemeManager.Apply(Store.Settings.Theme) || portuguese != L.IsPortuguese;
            _window.RefreshMascots();
            JumpLists.Refresh();
            MessageDialog.Show(_window, L.T("Setup restored"), L.F($"{result.Settings} settings, {result.Flags} Fast Flags and {result.Mods} mod files are back.")
                + (result.Visits + result.Notes > 0 ? L.T(" Your play time and game notes came too.") : "")
                + (result.SkippedFlags > 0 ? L.F($" {result.SkippedFlags} invalid flags were left out.") : "")
                + (result.SkippedMods > 0 ? L.F($" {result.SkippedMods} files that aren't safe as mods were left out.") : "")
                + L.F($"\n\nHow things were before: {Backup.BeforeRestore}"));
            // A fresh page: this one's switches still show, and would save, what was set before.
            if (restyled)
                _window.Reopen("Behaviour");
            else
                _window.ShowPage(new BehaviourPage(_window));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Logger.Error("BehaviourPage::Restore", ex);
            MessageDialog.Show(_window, L.T("Couldn't restore the backup"), SafeFile.Explain(ex));
            BackupButton.IsEnabled = RestoreButton.IsEnabled = true;
        }
    }

    private void RefreshHandler()
    {
        bool installed = Installer.IsInstalled;
        RegisterButton.IsEnabled = installed && !Installer.IsDefaultLauncher;
        UninstallButton.IsEnabled = installed;
        HandlerRow.Description = !installed
            ? L.T("Install Blox Code from Home first.")
            : Installer.IsDefaultLauncher
                ? L.T("The Play button on the Roblox site opens Blox Code.")
                : L.F($"Currently: {Installer.CurrentProtocolHandler() ?? L.T("not registered")}");
    }

    private void OnChannelChanged(object sender, TextChangedEventArgs e)
    {
        if (!_ready) return;
        string channel = ChannelBox.Text.Trim().ToLowerInvariant();
        Store.Settings.Channel = channel.Length == 0 ? Deployment.DefaultChannel : channel;
    }

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Store.Settings.CleanupOldVersions = Cleanup.IsChecked == true;
        Store.Settings.PrefetchUpdates = PrefetchToggle.IsChecked == true;
        Store.Settings.ConfirmLaunches = Confirm.IsChecked == true;
        Store.Settings.AutoUpdate = AutoUpdate.IsChecked == true;
        if (ActivityWatcher.DiscordAvailable)
            Store.Settings.DiscordRichPresence = Discord.IsChecked == true;
        Store.Settings.DiscordJoinButton = DiscordJoin.IsChecked == true;
        Store.Settings.ShowServerLocation = Location.IsChecked == true;
        Store.Settings.RememberGames = Remember.IsChecked == true;
        Store.Settings.MultiInstance = Multi.IsChecked == true;
        RefreshMulti();
        RefreshDiscordJoin();
        Store.SaveSettings();
    }

    private void OnPinChanged(object sender, TextChangedEventArgs e)
    {
        if (!_ready) return;
        string pin = PinBox.Text.Trim().ToLowerInvariant();
        Store.Settings.PinnedVersion = pin.Length == 0 ? null : pin;
        RefreshPin();
    }

    private void OnPinCurrent(object sender, RoutedEventArgs e)
    {
        Store.SaveState();   // Another Blox Code may have updated Roblox since this window opened.
        if (Store.State.VersionGuid is { } current)
            PinBox.Text = current;
    }

    private void RefreshPin()
    {
        string? pin = Store.Settings.PinnedVersion;
        PinButton.IsEnabled = Store.State.VersionGuid is { } current && current != pin;
        bool wrong = pin is not null && !Bootstrapper.PinnedVersionRegex().IsMatch(pin);
        PinRow.Description = pin is null || wrong
            ? L.T("Leave it empty to always use the newest one.")
            : L.T("Roblox stays on this version. Clear the box to get updates again.");
        PinError.Visibility = wrong ? Visibility.Visible : Visibility.Collapsed;
        Look.SetError(PinBox, wrong);
    }

    private void RefreshMulti()
    {
        int open = MultiInstance.RunningPlayers();
        string now = open switch { 0 => "", 1 => L.T(" 1 Roblox window is open now."), _ => L.F($" {open} Roblox windows are open now.") };
        MultiRow.Description = Store.Settings.MultiInstance
            ? L.T("Each game opens one more window; the open ones stay.") + now
            : L.T("Each game opens one more window instead of replacing the open one.") + now;
        CloseAllButton.IsEnabled = open > 0;
    }

    private void OnClearHistory(object sender, RoutedEventArgs e)
    {
        if (MessageDialog.Ask(_window, L.T("Clear your game history?"), L.T("Your recent games and all your play time, in Stats too, are erased. This can't be undone."), L.T("Clear"), L.T("Cancel"), danger: true))
        {
            bool cleared = GameHistory.Clear();
            JumpLists.Refresh();
            RefreshHistory(cleared);
            if (!cleared)
                MessageDialog.Show(_window, L.T("Couldn't clear the history"), L.T("Another program is using the file, or it can't be changed. Try again in a moment."));
        }
    }

    /// <summary>With no game remembered there is nothing to clear, and after clearing the button says that it did.</summary>
    private void RefreshHistory(bool cleared = false)
    {
        ClearHistoryButton.IsEnabled = !cleared && GameHistory.Load().Count > 0;
        ClearHistoryButton.Content = cleared ? L.T("Cleared") : L.T("Clear");
    }

    private void OnCloseAll(object sender, RoutedEventArgs e)
    {
        int open = MultiInstance.RunningPlayers();
        if (open == 0)
        {
            MessageDialog.Show(_window, L.T("No Roblox open"), L.T("There's no Roblox window to close."));
            return;
        }
        if (MessageDialog.Ask(_window, open == 1 ? L.T("Close Roblox?") : L.F($"Close all {open} Roblox windows?"), L.T("Anything unsaved in those games is lost."), L.T("Close all"), L.T("Cancel"), danger: true))
        {
            MultiInstance.CloseAllPlayers();
            MultiInstance.RemoveIdleJunctions();
            RefreshMulti();
        }
    }

    private async Task MeasureCleanupAsync()
    {
        long bytes = await Task.Run(DiskCleanup.Measure);
        CleanRow.Description = bytes < 1 << 20
            ? L.T("Nothing worth cleaning: no old Roblox versions, downloads or logs piling up.")
            : L.F($"{DiskCleanup.Size(bytes)} in old Roblox versions, cached downloads and old logs.");
        CleanButton.IsEnabled = bytes >= 1 << 20;
    }

    private async void OnCleanUp(object sender, RoutedEventArgs e)
    {
        CleanButton.IsEnabled = false;
        CleanRow.Description = L.T("Cleaning…");
        long freed = await Task.Run(DiskCleanup.Run);
        CleanRow.Description = L.F($"Freed {DiskCleanup.Size(freed)}.");
    }

    private void RefreshDiscordJoin() => DiscordJoin.IsEnabled = Discord.IsEnabled && Discord.IsChecked == true;

    private void RefreshUpdateStatus(string? message = null)
    {
        bool usable = Updater.IsConfigured && Paths.IsRunningInstalled;
        AutoUpdate.IsEnabled = Updater.IsConfigured;
        CheckUpdatesButton.IsEnabled = usable;
        UpdateRow.Description = message ?? (!Updater.IsConfigured
            ? L.F($"Version {Updater.Current}. This build has no update source (set UpdateRepository in Directory.Build.props).")
            : !Paths.IsRunningInstalled
                ? L.F($"Version {Updater.Current}. Install Blox Code from Home to get updates.")
                : L.F($"Version {Updater.Current}. New versions come from the project's page on GitHub."));
    }

    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        using var busy = CheckUpdatesButton.Busy();
        UpdateRow.Description = L.T("Checking…");
        try
        {
            var update = await Updater.CheckAsync(App.Http, TimeSpan.FromSeconds(15), CancellationToken.None);
            if (update is null)
            {
                RefreshUpdateStatus(L.F($"Version {Updater.Current}. You're on the latest version."));
                return;
            }

            if (MessageDialog.Ask(_window, L.F($"Blox Code v{update.Version} is out"), L.F($"You have v{Updater.Current}. Update and reinstall now? Blox Code will reopen right after."), L.T("Update now"), L.T("Later")))
            {
                Store.SaveSettings();
                var updater = BootstrapperWindow.ForUpdate(update, Array.Empty<string>());
                Application.Current.MainWindow = updater;
                updater.Show();
                _window.Close();
                return;
            }
            RefreshUpdateStatus(L.F($"v{update.Version} is available. It installs by itself the next time Blox Code opens."));
        }
        catch (Exception ex)
        {
            Logger.Warn("BehaviourPage::OnCheckUpdates", ex.Message);
            RefreshUpdateStatus(L.F($"Couldn't check for updates. {Updater.Explain(ex)}"));
        }
    }

    private void OnRegister(object sender, RoutedEventArgs e)
    {
        Installer.RegisterProtocols();
        RefreshHandler();
    }

    private void OnForceReinstall(object sender, RoutedEventArgs e)
    {
        Store.State.ForceReinstall = !Store.State.ForceReinstall;
        Store.SaveState();
        RefreshReinstall();
    }

    private void RefreshReinstall()
    {
        bool scheduled = Store.State.ForceReinstall;
        ReinstallRow.Description = scheduled
            ? L.T("Scheduled: Roblox will be reinstalled the next time it opens.")
            : L.T("Downloads the whole of Roblox again the next time it opens.");
        ReinstallButton.Content = scheduled ? L.T("Don't reinstall") : L.T("Reinstall next launch");
    }

    private void OnUninstall(object sender, RoutedEventArgs e)
    {
        if (!MessageDialog.Ask(_window, L.T("Uninstall Blox Code?"),
                Installer.UninstallWarning, L.T("Uninstall"), L.T("Cancel"), danger: true))
            return;
        if (Installer.IsRobloxOpen()
            && !MessageDialog.Ask(_window, L.T("Roblox is open"), Installer.RobloxOpenWarning, L.T("Close it and uninstall"), L.T("Cancel"), danger: true))
            return;

        Installer.Uninstall();
        Application.Current.Shutdown();
    }
}
