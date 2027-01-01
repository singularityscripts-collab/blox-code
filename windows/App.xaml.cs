using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using BloxCode.Core;
using BloxCode.UI;

namespace BloxCode;

public partial class App : Application
{
    public static readonly HttpClient Http = CreateHttpClient();

    public static string Version => typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Start-up dialogs must not count as "the last window" and end the app early.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // Hooked first, so even a failure creating the data folder is caught and logged.
        DispatcherUnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Logger.Error("App::UnhandledException", args.ExceptionObject as Exception ?? new Exception(args.ExceptionObject?.ToString()));
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Logger.Error("App::UnobservedTaskException", args.Exception);
            args.SetObserved();
        };

        try
        {
            Paths.EnsureCreated();
            Logger.Initialize();
            Logger.Info("App::OnStartup", $"Blox Code {Version} - args: {string.Join(' ', e.Args)}");
            await StartAsync(e.Args);
        }
        catch (Exception ex)
        {
            // Nothing is on screen yet and ShutdownMode is explicit: without this the process would
            // linger invisibly forever.
            Logger.Error("App::OnStartup", ex);
            MessageDialog.Show(null, L.T("Blox Code couldn't start"), $"{ex.Message}\n\nLog: {Logger.FilePath}");
            Shutdown(1);
        }
    }

    private async Task StartAsync(string[] args)
    {
        Store.Load();
        L.Use(Store.Settings.Language);
        ThemeManager.Apply(Store.Settings.Theme);
        ThemeManager.FollowSystemTheme();
        // After a self-update the Apps & Features entry must show the new version.
        Updater.AfterUpgrade = Installer.RefreshAfterUpgrade;

        var launch = LaunchSettings.Parse(args);
        MultiInstance.ThisLaunch = launch.Several;

        if (launch.Upgrade)
        {
            // We are the new version, started from Temp\Updates: swap ourselves in and hand over.
            if (!Updater.ApplyUpgrade(launch.ForwardArgs))
            {
                MessageDialog.Show(null, L.T("Update didn't finish"), L.F($"Blox Code couldn't replace its installed copy, so it'll keep using the current version and try again next time.\n\nLog: {Logger.FilePath}"));
                // Still do what the user originally asked for (e.g. join the game) with the old copy.
                Updater.RunInstalled(launch.ForwardArgs);
            }
            Shutdown();
            return;
        }

        Updater.CleanupUpdatesFolder();
        Updater.NoteInstalledVersion();
        // A newer file opened by hand, next to an older installed copy: take its place, if they agree.
        if (launch is { Mode: LaunchMode.Menu, NoUpdate: false } && Updater.OlderInstalledCopy() is { } older
            && MessageDialog.Ask(null, L.T("Update the installed Blox Code?"),
                L.F($"This file is v{Updater.Current}, and v{older} is installed on this PC. Updating keeps your settings and mods."), L.T("Update now"), L.T("Not now")))
        {
            if (Updater.ApplyUpgrade(launch.ForwardArgs))
            {
                Shutdown();
                return;
            }
            MessageDialog.Show(null, L.T("Update didn't finish"), L.T("Close every Blox Code and Roblox window and open this file again."));
        }
        // A game that ended with nobody to tidy up (a crash, a power cut) may have left the power plan switched.
        Optimizer.Recover();
        // Roblox's own updater re-registers roblox:// for itself; an installed Blox Code takes it back, as Bloxstrap does.
        if (launch.Mode != LaunchMode.Uninstall)
            Installer.ReclaimLinksFromRoblox();

        // On a slow network this takes seconds: a window says so, and goes on with what comes next.
        BootstrapperWindow? opening = null;
        var search = FindUpdateAsync(launch);
        if (await Task.WhenAny(search, Task.Delay(400)) != search)
        {
            opening = BootstrapperWindow.ForSearch();
            opening.Show();
        }
        var update = await search;
        if (opening is { IsClosed: true })
        {
            Shutdown();
            return;
        }
        if (update is not null)
        {
            if (opening is not null)
                opening.Update(update, launch.ForwardArgs);
            else
                BootstrapperWindow.ForUpdate(update, launch.ForwardArgs).Show();
            ShutdownMode = ShutdownMode.OnLastWindowClose;
            return;
        }
        if (opening is not null && (launch.Mode is not (LaunchMode.Player or LaunchMode.Studio) || (Store.Settings.ConfirmLaunches && !launch.Quiet)))
        {
            opening.Close();
            opening = null;
        }

        switch (launch.Mode)
        {
            case LaunchMode.Player:
            case LaunchMode.Studio:
                if (Store.Settings.ConfirmLaunches && !launch.Quiet &&
                    !MessageDialog.Ask(null, L.T("Launch Roblox?"), L.T("Something asked Blox Code to start Roblox."), L.T("Launch"), L.T("Not now")))
                {
                    Shutdown();
                    return;
                }
                if (opening is not null)
                    opening.Launch(launch);
                else
                    new BootstrapperWindow(launch).Show();
                break;

            case LaunchMode.Uninstall:
                bool robloxOpen = Installer.IsRobloxOpen();
                if (launch.Quiet && robloxOpen)
                {
                    // Nobody to ask, and a game in progress isn't closed on anyone.
                    Logger.Warn("App::Uninstall", "Roblox is open: nothing was removed");
                    Shutdown(1);
                    return;
                }
                if (launch.Quiet || (MessageDialog.Ask(null, L.T("Uninstall Blox Code?"),
                        Installer.UninstallWarning, L.T("Uninstall"), L.T("Cancel"), danger: true)
                    && (!robloxOpen || MessageDialog.Ask(null, L.T("Roblox is open"), Installer.RobloxOpenWarning, L.T("Close it and uninstall"), L.T("Cancel"), danger: true))))
                {
                    Installer.Uninstall();
                }
                Shutdown();
                break;

            default:
                // A plain start asks first, like Bloxstrap: play now, or open the settings. -menu skips it.
                if (!launch.ExplicitMenu)
                {
                    var menu = new LaunchMenuWindow();
                    menu.ShowDialog();
                    switch (menu.Choice)
                    {
                        case LaunchMenuChoice.LaunchRoblox:
                            new BootstrapperWindow(LaunchSettings.ForPlayer()).Show();
                            ShutdownMode = ShutdownMode.OnLastWindowClose;
                            return;
                        case LaunchMenuChoice.LaunchStudio:
                            new BootstrapperWindow(LaunchSettings.ForStudio()).Show();
                            ShutdownMode = ShutdownMode.OnLastWindowClose;
                            return;
                        case LaunchMenuChoice.None:
                            Shutdown();
                            return;
                    }
                }

                // One menu at a time: two would overwrite each other's settings. Bring the open one forward.
                // Per settings folder: two menus on the same settings would overwrite each other, a
                // separate (test or portable) settings folder can't clash.
                bool first = false;
                try { _menuLock = new Mutex(true, MenuName(), out first); }
                catch (UnauthorizedAccessException) { }   // Open in a Blox Code started as administrator.
                if (!first)
                {
                    Logger.Info("App::Start", "Found an already existing menu window");
                    FocusOtherInstance();
                    Shutdown();
                    return;
                }
                new MainWindow().Show();
                break;
        }

        ShutdownMode = ShutdownMode.OnLastWindowClose;
    }

    private static string MenuName()
    {
        string scope = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Paths.Config.ToLowerInvariant())))[..12];
        return Paths.Config == Path.Combine(Paths.LocalAppData, "BloxCode") ? "BloxCode-Menu" : "BloxCode-Menu-" + scope;
    }

    private static Mutex? _menuLock;
    private bool _reportingError;

    /// <summary>
    /// The settings window closed. After Play this process carries on in the background (Discord,
    /// history, multi-instance) for as long as Roblox runs; it must not keep the menu "open" meanwhile,
    /// or every later start would think a menu is showing and quit. Called on the UI thread, which owns the lock.
    /// </summary>
    public static void MenuClosed()
    {
        if (_menuLock is not { } menuLock)
            return;
        _menuLock = null;
        try { menuLock.ReleaseMutex(); }
        catch (ApplicationException) { }   // Not owned by this thread: closing the handle frees it all the same.
        menuLock.Dispose();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        MenuClosed();
        base.OnExit(e);
    }

    /// <summary>Marks the settings window, for another Blox Code to tell it from a launch window, the bar over the game and the notices.</summary>
    public static void MarkMenu(IntPtr window) => SetProp(window, MenuName(), 1);

    /// <summary>
    /// The game is over and nothing is left to do in the background. A window still open (a note being written, the
    /// way back to a server that dropped, the list of servers) is in use, though: it goes when the person closes it.
    /// </summary>
    public static void ExitOnceUnused(Application app)
    {
        bool Exit()
        {
            if (app.Windows.OfType<Window>().Any(w => w.IsVisible))
                return false;
            app.Shutdown();
            return true;
        }
        if (Exit())
            return;
        // Looked at now and then instead of when one closes: a notice may open the next one as it goes.
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (Exit())
                timer.Stop();
        };
        timer.Start();
    }

    private static void FocusOtherInstance()
    {
        IntPtr menu = IntPtr.Zero;
        string name = MenuName();
        EnumWindows((window, _) =>
        {
            if (GetProp(window, name) != IntPtr.Zero && IsWindowVisible(window))
                menu = window;
            return menu == IntPtr.Zero;
        }, IntPtr.Zero);
        if (menu != IntPtr.Zero)
        {
            BringForward(menu);
            return;
        }

        using var current = System.Diagnostics.Process.GetCurrentProcess();
        foreach (var process in System.Diagnostics.Process.GetProcessesByName(current.ProcessName))
        {
            using (process)
            {
                if (process.Id == current.Id || process.MainWindowHandle == IntPtr.Zero)
                    continue;
                BringForward(process.MainWindowHandle);
                return;
            }
        }
    }

    private static void BringForward(IntPtr window)
    {
        if (IsIconic(window))   // Asked of a maximized one, "restore" makes it small.
            ShowWindow(window, SW_RESTORE);
        SetForegroundWindow(window);
    }

    private const int SW_RESTORE = 9;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool SetProp(IntPtr hWnd, string name, IntPtr value);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr GetProp(IntPtr hWnd, string name);

    private delegate bool EachWindow(IntPtr window, IntPtr data);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnumWindows(EachWindow each, IntPtr data);

    /// <summary>
    /// Every start of the installed copy asks GitHub for something newer. The check is capped at a
    /// few seconds so a slow network never holds up a game launch for long.
    /// </summary>
    private static async Task<UpdateInfo?> FindUpdateAsync(LaunchSettings launch)
    {
        if (launch.NoUpdate || launch.Mode == LaunchMode.Uninstall || !Store.Settings.AutoUpdate
            || !Paths.IsRunningInstalled || !Updater.IsConfigured)
            return null;

        try
        {
            return await Updater.CheckAsync(Http, TimeSpan.FromSeconds(4), CancellationToken.None);
        }
        catch (Exception ex)
        {
            Logger.Warn("App::FindUpdate", $"Update check failed: {ex.Message}");
            return null;
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var http = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            // Fail fast on a host that never accepts the connection instead of waiting on the OS (~21 s).
            ConnectTimeout = TimeSpan.FromSeconds(10),
        })
        {
            Timeout = TimeSpan.FromMinutes(10),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"BloxCode/{Version}");
        return http;
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Logger.Error("App::OnUnhandledException", e.Exception);
        e.Handled = true;

        // If showing the dialog itself fails, don't recurse into this handler forever.
        if (_reportingError)
            return;
        _reportingError = true;
        try
        {
            MessageDialog.Show(null, L.T("Something went wrong"), e.Exception.Message + $"\n\nLog: {Logger.FilePath}");
        }
        catch (Exception dialogError)
        {
            Logger.Error("App::OnUnhandledException", dialogError);
        }
        finally
        {
            _reportingError = false;
        }

        // If the failure took the only window with it, don't leave a headless process behind.
        if (!Windows.OfType<Window>().Any(w => w.IsVisible))
            Shutdown(1);
    }
}
