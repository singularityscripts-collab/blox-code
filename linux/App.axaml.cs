using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using BloxCode.Core;
using BloxCode.Linux.Platform;
using BloxCode.Linux.Runtime;
using BloxCode.Linux.UI;

namespace BloxCode.Linux;

public partial class App : Application
{
    public static readonly HttpClient Http = CreateHttpClient();

    private static MenuInstance? _menu;
    private static bool _reportingError;
    private static bool _testing;   // A UI self-test is running: an error ends it instead of asking anyone.
    private static DispatcherTimer? _flagSync;

    private static IClassicDesktopStyleApplicationLifetime? Desktop =>
        Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        if (Desktop is { } desktop)
            Dispatcher.UIThread.Post(() => _ = StartupAsync(desktop.Args ?? Array.Empty<string>()));
    }

    private static async Task StartupAsync(string[] args)
    {
        // Hooked first, so even a failure creating the data folders is caught and logged.
        Dispatcher.UIThread.UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Logger.Error("App::UnhandledException", e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString()));
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Logger.Error("App::UnobservedTaskException", e.Exception);
            e.SetObserved();
        };

        try
        {
            Paths.EnsureCreated();
            Logger.Initialize();
            Logger.Info("App::Startup", $"Blox Code {Updater.Current} (Linux) - args: {string.Join(' ', args)} - {Distro.Current.Name}, {Distro.Session}");
            await StartAsync(args);
        }
        catch (Exception ex)
        {
            // Nothing is on screen yet and shutdown is explicit: without this the process would linger.
            Logger.Error("App::Startup", ex);
            if (args.Contains("--self-test"))
                Console.Error.WriteLine($"ui FAILED: {ex}");
            else
                await MessageDialog.ShowAsync(null, L.T("Blox Code couldn't start"), $"{ex.Message}\n\nLog: {Logger.FilePath}");
            Exit(1);
        }
    }

    private static async Task StartAsync(string[] args)
    {
        Store.Load();
        SystemLanguage.Use(Store.Settings.Language);
        ThemeManager.Apply(Store.Settings.Theme);
        Updater.AfterUpgrade = () => DesktopIntegration.RefreshAfterUpgrade(Icon);
        Store.SettingsSaved += ScheduleFlagSync;

        var launch = LaunchSettings.Parse(args.Where(a => a != "--ui" && a != "--self-test").ToArray());

        if (args.Contains("--self-test"))
        {
            await TestUiAsync();
            return;
        }

        if (launch.Upgrade)
        {
            // We are the new version, started from the updates folder: swap ourselves in and hand over.
            if (!Updater.ApplyUpgrade(launch.ForwardArgs))
            {
                await MessageDialog.ShowAsync(null, L.T("Update didn't finish"), L.F($"Blox Code couldn't replace its installed copy, so it'll keep using the current version and try again next time.\n\nLog: {Logger.FilePath}"));
                Updater.RunInstalled(launch.ForwardArgs);
            }
            Exit();
            return;
        }

        Updater.CleanupUpdatesFolder();
        Updater.NoteInstalledVersion();
        // A newer AppImage opened by hand, next to an older installed copy: take its place, if they agree.
        if (launch is { Mode: LaunchMode.Menu, NoUpdate: false } && Updater.OlderInstalledCopy() is not null
            && await MessageDialog.AskAsync(null, L.T("Update the installed Blox Code?"),
                L.F($"This AppImage is v{Updater.Current}, newer than the one installed. Updating keeps your settings and mods."), L.T("Update now"), L.T("Not now")))
        {
            if (Updater.ApplyUpgrade(launch.ForwardArgs))
            {
                Exit();
                return;
            }
            await MessageDialog.ShowAsync(null, L.T("Update didn't finish"), L.F($"Blox Code couldn't replace its installed copy.\n\nLog: {Logger.FilePath}"));
        }
        // Sober's updates re-register roblox:// for Sober; an installed Blox Code takes the links back.
        if (launch.Mode != LaunchMode.Uninstall)
            await DesktopIntegration.ReclaimLinksFromSoberAsync();

        // On a slow network this takes seconds: a window says so, and goes on with what comes next.
        LaunchWindow? opening = null;
        var search = FindUpdateAsync(launch);
        if (await Task.WhenAny(search, Task.Delay(400)) != search)
        {
            opening = LaunchWindow.ForSearch();
            opening.Show();
        }
        var update = await search;
        if (opening is { IsClosed: true })
        {
            Exit();
            return;
        }
        if (update is not null)
        {
            if (opening is null)
                Show(LaunchWindow.ForUpdate(update, launch.ForwardArgs));
            else
            {
                CloseWithLastWindow();
                opening.Update(update, launch.ForwardArgs);
            }
            return;
        }
        if (opening is not null && (launch.Mode != LaunchMode.Player || (Store.Settings.ConfirmLaunches && !launch.Quiet)))
        {
            opening.Close();
            opening = null;
        }

        switch (launch.Mode)
        {
            case LaunchMode.Player:
                if (Store.Settings.ConfirmLaunches && !launch.Quiet &&
                    !await MessageDialog.AskAsync(null, L.T("Launch Roblox?"), L.T("Something asked Blox Code to start Roblox."), L.T("Launch"), L.T("Not now")))
                {
                    Exit();
                    return;
                }
                if (opening is null)
                    Show(LaunchWindow.ForLaunch(launch));
                else
                {
                    CloseWithLastWindow();
                    opening.Launch(launch);
                }
                break;

            case LaunchMode.Uninstall:
                if (launch.Quiet || await MessageDialog.AskAsync(null, L.T("Uninstall Blox Code?"),
                        DesktopIntegration.UninstallWarning,
                        L.T("Uninstall"), L.T("Cancel"), danger: true))
                {
                    await DesktopIntegration.UninstallAsync();
                }
                Exit();
                break;

            default:
                // A plain start asks first, like Bloxstrap: play now, or open the settings. -menu skips it.
                if (!launch.ExplicitMenu)
                {
                    switch (await LaunchMenuWindow.AskAsync())
                    {
                        case LaunchMenuChoice.LaunchRoblox:
                            Show(LaunchWindow.ForLaunch(LaunchSettings.ForPlayer()));
                            return;
                        case LaunchMenuChoice.None:
                            Exit();
                            return;
                    }
                }
                if (!OpenMenu())
                    Exit();
                break;
        }
    }

    /// <summary>CI's UI smoke test: every page of the real menu in every style, light and dark, then a clean exit. An error on any of them fails it.</summary>
    private static async Task TestUiAsync()
    {
        _testing = true;
        var (style, theme) = (Store.Settings.Style, Store.Settings.Theme);
        bool animations = Store.Settings.Animations;
        Store.Settings.Animations = Environment.GetEnvironmentVariable("BLOXCODE_UI_SHOTS") is null && animations;   // Not caught halfway in a picture.
        var window = new MainWindow();
        window.Show();
        await Task.Delay(TimeSpan.FromSeconds(1));
        await MotionTest.RunAsync();
        await PagesTest.RunAsync(window);
        int pages = 0;
        foreach (var language in new[] { AppLanguage.English, AppLanguage.Portuguese })
        foreach (var (nextStyle, nextTheme) in new[] { (AppStyle.Manual, AppTheme.Light), (AppStyle.Manual, AppTheme.Dark), (AppStyle.Fase, AppTheme.Dark), (AppStyle.Fase, AppTheme.Light),
            (AppStyle.Virada, AppTheme.Light), (AppStyle.Virada, AppTheme.Dark) })
        {
            Store.Settings.Style = nextStyle;
            bool relabelled = L.IsPortuguese != (language == AppLanguage.Portuguese);
            SystemLanguage.Use(language);
            if (ThemeManager.Apply(nextTheme) || relabelled)
                window = window.Reopen("Home");
            foreach (var tab in window.Shell.Tabs)
            {
                tab.IsChecked = true;
                await Task.Delay(120);
                if (window.Shell.PageHost.Content is not Control { Bounds.Height: > 100 })
                    throw new InvalidOperationException($"{tab.Tag} didn't render in {nextStyle}, {nextTheme}");
                pages++;
                string shot = $"{(L.IsPortuguese ? "pt" : "en")}-{nextStyle}-{nextTheme}-{tab.Tag}";
                SaveShot(window, shot);
                if ((string?)tab.Tag == "Tools" && (window.Shell.PageHost.Content as UserControl)?.Content is ScrollViewer scroll)
                {
                    scroll.ScrollToEnd();
                    await Task.Delay(60);
                    SaveShot(window, shot + "2");
                }
            }
            var note = UI.NoteWindow.Show(new GameNote { PlaceId = 1, Game = "Blox Fruits" });
            await Task.Delay(120);
            SaveShot(note, $"{(L.IsPortuguese ? "pt" : "en")}-{nextStyle}-{nextTheme}-Note");
            note.Close();
            var servers = new UI.ServerBrowserWindow(1, "Blox Fruits");
            servers.Show();
            await Task.Delay(120);
            if (servers.Bounds.Height < 100)
                throw new InvalidOperationException($"The server list didn't render in {nextStyle}, {nextTheme}");
            SaveShot(servers, $"{(L.IsPortuguese ? "pt" : "en")}-{nextStyle}-{nextTheme}-Servers");
            servers.Close();
            window.ShowPage(new UI.Pages.FastFlagEditorPage(window));
            await Task.Delay(120);
        }
        (Store.Settings.Style, Store.Settings.Theme, Store.Settings.Animations) = (style, theme, animations);
        Store.SaveSettings();
        Logger.Info("App::SelfTest", $"Menu rendered at {window.Bounds.Width}x{window.Bounds.Height}, {pages} pages");
        Console.WriteLine($"ui ok: menu rendered at {window.Bounds.Width}x{window.Bounds.Height}, {pages} pages in 3 styles, light and dark, in 2 languages");
        _testing = false;
        Exit(0);
    }

    /// <summary>With BLOXCODE_UI_SHOTS set to a folder, the UI test leaves a picture of each page there.</summary>
    private static void SaveShot(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("BLOXCODE_UI_SHOTS") is not { Length: > 0 } folder)
            return;
        using var picture = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
        picture.Render(window);
        picture.Save(Path.Combine(Directory.CreateDirectory(folder).FullName, name + ".png"));
    }

    /// <summary>Opens the menu unless one is already open (that one is brought forward instead).</summary>
    public static bool OpenMenu()
    {
        _menu ??= MenuInstance.Claim(() => Dispatcher.UIThread.Post(FocusMenu));
        if (_menu is null)
        {
            Logger.Info("App::OpenMenu", "Found an already existing menu window");
            return false;
        }
        Show(new MainWindow());
        return true;
    }

    /// <summary>The menu closed (maybe into a launch): another start may open a menu again.</summary>
    public static void MenuClosed()
    {
        FinishFlagSync();
        _menu?.Dispose();
        _menu = null;
    }

    private static void FocusMenu()
    {
        if (Desktop?.Windows.OfType<MainWindow>().FirstOrDefault() is { } menu)
        {
            if (menu.WindowState == WindowState.Minimized)
                menu.WindowState = WindowState.Normal;
            menu.Activate();
        }
    }

    /// <summary>Shows a window and from then on quits when the last one closes.</summary>
    public static void Show(Window window)
    {
        window.Show();
        CloseWithLastWindow();
    }

    private static void CloseWithLastWindow()
    {
        if (Desktop is { } desktop)
            desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
    }

    public static void Exit(int code = 0)
    {
        if (_testing && code == 0)
        {
            Console.Error.WriteLine($"ui FAILED: the program ended in the middle of the test\n{Environment.StackTrace}");
            code = 1;
        }
        FinishFlagSync();
        _menu?.Dispose();
        _menu = null;
        if (Desktop is { } desktop)
            desktop.Shutdown(code);
        else
            Environment.Exit(code);
    }

    /// <summary>
    /// The game is over and nothing is left to do in the background. A window still open (a note being written) is in
    /// use, though: it goes when the person closes it.
    /// </summary>
    /// <returns>What goes on looking; null when the program is on its way out.</returns>
    public static DispatcherTimer? ExitOnceUnused()
    {
        static bool InUse() => Desktop?.Windows.Any(w => w.IsVisible) == true;
        if (!InUse())
        {
            Exit();
            return null;
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (InUse())
                return;
            timer.Stop();
            Exit();
        };
        timer.Start();
        return timer;
    }

    /// <summary>The Bit icon as PNG bytes, for the hicolor theme.</summary>
    public static byte[] Icon(int size)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://BloxCode/Assets/bloxcode-{size}.png"));
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>
    /// Fast Flags go into Sober's config as soon as they're saved (a little debounced), so they also
    /// apply when Sober is opened directly rather than through Blox Code. Runs on the UI thread, the
    /// only one that edits the flags while a menu is open.
    /// </summary>
    private static void ScheduleFlagSync()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(ScheduleFlagSync);
            return;
        }

        if (_flagSync is null)
        {
            _flagSync = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _flagSync.Tick += (_, _) => FinishFlagSync();
        }
        _flagSync.Stop();
        _flagSync.Start();
    }

    /// <summary>Writes what is still waiting; closing the menu saves too, and the program may end before the timer.</summary>
    private static void FinishFlagSync()
    {
        if (_flagSync is not { IsEnabled: true })
            return;
        _flagSync.Stop();
        if (Store.Uninstalled)
            return;
        try
        {
            if (Directory.Exists(Sober.AppDir) || File.Exists(Sober.ConfigFile))
                SoberConfig.ApplyFastFlags();
        }
        catch (Exception ex)
        {
            Logger.Warn("App::FlagSync", ex.Message);
        }
    }

    /// <summary>
    /// Every start of the installed copy asks GitHub for something newer, capped at a few seconds so a slow network never holds up a game launch.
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
            ConnectTimeout = TimeSpan.FromSeconds(10),
        })
        {
            Timeout = TimeSpan.FromMinutes(10),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"BloxCode/{Updater.Current}");
        return http;
    }

    private static async void OnUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Logger.Error("App::OnUnhandledException", e.Exception);
        e.Handled = true;
        if (_testing)
        {
            Console.Error.WriteLine($"ui FAILED: {e.Exception}");
            Exit(1);
            return;
        }

        // If showing the dialog itself fails, don't recurse into this handler forever.
        if (_reportingError)
            return;
        _reportingError = true;
        try
        {
            await MessageDialog.ShowAsync(Desktop?.Windows.FirstOrDefault(w => w.IsVisible), L.T("Something went wrong"), e.Exception.Message + $"\n\nLog: {Logger.FilePath}");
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
        if (Desktop is { } desktop && !desktop.Windows.Any(w => w.IsVisible))
            Exit(1);
    }
}
