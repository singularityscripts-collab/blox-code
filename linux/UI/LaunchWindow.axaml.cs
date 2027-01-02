using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BloxCode.Core;
using BloxCode.Linux.Platform;
using BloxCode.Linux.Runtime;

namespace BloxCode.Linux.UI;

/// <summary>
/// The launch screen: what Blox Code is doing while it gets Sober ready, drawn by an <see cref="OpeningView"/>.
/// Also used for self-updates, for installing Sober, and as a preview from the Appearance page.
/// </summary>
public partial class LaunchWindow : Window
{
    private readonly CancellationTokenSource _cts = new();
    private readonly DispatcherTimer _ticker = new() { Interval = TimeSpan.FromMilliseconds(130) };
    private readonly Stopwatch _still = Stopwatch.StartNew();   // Since what is shown last changed.
    private readonly OpeningView _view = OpeningView.ForStyle();

    private OpeningState _state = new(L.T("Getting ready"));
    private bool _finished;
    private bool _closed;
    private SoberLauncher? _starting;
    private string[]? _continueArgs;

    public LaunchWindow()
    {
        InitializeComponent();
        Localizer.Apply(this);
        ViewHost.Content = _view;
        _view.Cancel.Click += OnCancel;
        _view.SetVersion($"Blox Code {Updater.Current}");
        Present(_state);
        Chrome.MakeDragArea(this, _view.Bar, maximizeOnDoubleClick: false);

        _ticker.Tick += (_, _) => Tick();
        _ticker.Start();
        Closing += (_, e) =>
        {
            // First, so that Sober either isn't opened, or was already past the point of stopping.
            _cts.Cancel();
            if (_starting is not { PastStopping: true } || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
                return;
            // Sober is opening all the same: out of sight, but what follows the game still has to start.
            e.Cancel = true;
            Hide();
        };
        Closed += (_, _) => { _closed = true; _ticker.Stop(); _cts.Cancel(); };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                OnCancel(this, new RoutedEventArgs());
        };
    }

    /// <summary>A real launch: Fast Flags and mods into Sober, then Sober itself.</summary>
    public static LaunchWindow ForLaunch(LaunchSettings launch)
    {
        var window = new LaunchWindow();
        window.Opened += async (_, _) => await window.RunLaunchAsync(launch);
        return window;
    }

    /// <summary>Preview mode for the Appearance page: plays a fake launch, starts nothing.</summary>
    public static LaunchWindow Preview()
    {
        var window = new LaunchWindow { WindowStartupLocation = WindowStartupLocation.CenterOwner };
        window.Opened += async (_, _) => await window.RunPreviewAsync();
        return window;
    }

    /// <summary>Self-update: download the new Blox Code, restart into it with the same arguments.</summary>
    public static LaunchWindow ForUpdate(UpdateInfo update, string[] forwardArgs)
    {
        var window = new LaunchWindow();
        window.Opened += (_, _) => window.Update(update, forwardArgs);
        return window;
    }

    /// <summary>While Blox Code asks for a newer version; <see cref="Launch"/> or <see cref="Update"/> goes on in the same window.</summary>
    public static LaunchWindow ForSearch()
    {
        var window = new LaunchWindow();
        window.Present(new OpeningState(L.T("Looking for a newer Blox Code")));
        return window;
    }

    /// <summary>Closed, or on its way out: "Cancel" was chosen.</summary>
    public bool IsClosed => _closed || _cts.IsCancellationRequested;

    public async void Launch(LaunchSettings launch)
    {
        Present(new OpeningState(L.T("Getting ready")));
        await RunLaunchAsync(launch);
    }

    public async void Update(UpdateInfo update, string[] forwardArgs)
    {
        _view.SetVersion($"Blox Code {Updater.Current} → {update.Version}");
        await RunUpdateAsync(update, forwardArgs);
    }

    /// <summary>Installs Sober from Flathub; <paramref name="done"/> runs on success.</summary>
    public static LaunchWindow ForSoberInstall(Action done)
    {
        var window = new LaunchWindow { WindowStartupLocation = WindowStartupLocation.CenterOwner };
        window._view.SetVersion(L.T("From Flathub, for your user"));
        window.Opened += async (_, _) => await window.RunSoberInstallAsync(done);
        return window;
    }

    private async Task RunLaunchAsync(LaunchSettings launch)
    {
        try
        {
            // Only one launch at a time; a second one waits for the first (and may be cancelled meanwhile).
            using var gate = InstanceLock.TryAcquire("launch") ?? await WaitForGateAsync();
            var launcher = _starting = new SoberLauncher(launch, new Progress<BootstrapProgress>(OnProgress));
            try
            {
                await Task.Run(() => launcher.RunAsync(_cts.Token));
            }
            finally
            {
                _starting = null;
            }
            gate?.Dispose();

            if (launcher.SoberVersion is { } version)
                _view.SetVersion($"Sober {version}, Blox Code {Updater.Current}");
            Succeed(launch.NoLaunch ? L.T("Sober is ready") : L.T("Roblox is running"),
                launcher.FailedMods.Count switch { 0 => "", 1 => L.T("One mod couldn't be applied; the log says which."), var n => L.F($"{n} mods couldn't be applied; the log says which.") });
            if (launcher.LaunchedAt is { } launchedAt && SoberActivity.IsWanted)
                WatchSober(launchedAt);
            await Task.Delay(1400);
            SafeClose();
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            SafeClose();
        }
        catch (Exception ex)
        {
            Logger.Error("LaunchWindow::RunLaunch", ex);
            if (_cts.IsCancellationRequested)
                SafeClose();   // Nobody is waiting for it any more.
            else if (ex is SoberMissingException)
                Fail(L.T("Sober isn't ready"), ex.Message, L.T("Open Blox Code"), OpenMenu);
            else
                Fail(Describe(ex), ex is SoberLaunchException { Output: { Length: > 0 } output } ? output.Split('\n').Last() : L.T("The log has the details."),
                    L.T("Try again"), () => Again(launch));
        }
    }

    /// <summary>Stays in the background (no window) while Sober runs: recent games and the server notice.</summary>
    private static void WatchSober(DateTime launchedAt)
    {
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var watching = Task.Run(() => SoberActivity.RunAsync(App.Http, launchedAt, () => Sober.IsRunning, SoberActivity.Notify, CancellationToken.None,
            note => Dispatcher.UIThread.Post(() => NoteWindow.Show(note, overGame: true))));
        // With another watcher at it there is nothing to do, and the window still has to say that Roblox opened.
        Task.WhenAll(watching, Task.Delay(TimeSpan.FromSeconds(2))).ContinueWith(_ => Dispatcher.UIThread.Post(() => App.ExitOnceUnused()));
    }

    private async Task<InstanceLock?> WaitForGateAsync()
    {
        OnProgress(new BootstrapProgress(BootstrapPhase.Connecting, L.T("Waiting for another Blox Code launch to finish")));
        return await InstanceLock.AcquireAsync("launch", TimeSpan.FromMinutes(3), _cts.Token);
    }

    private async Task RunUpdateAsync(UpdateInfo update, string[] forwardArgs)
    {
        try
        {
            var progress = new Progress<(long Done, long Total)>(p =>
                OnProgress(new BootstrapProgress(BootstrapPhase.Downloading, L.T("Updating Blox Code"),
                    p.Total > 0 ? (double)p.Done / p.Total : null, L.F($"{p.Done / 1048576.0:0.0} MB of {p.Total / 1048576.0:0} MB"))));

            OnProgress(new BootstrapProgress(BootstrapPhase.Downloading, L.T("Updating Blox Code")));
            string file = await Updater.DownloadAsync(App.Http, update, progress, _cts.Token);

            OnProgress(new BootstrapProgress(BootstrapPhase.Installing, L.T("Updating Blox Code")));
            Updater.LaunchUpgrade(file, forwardArgs);
            Succeed(L.F($"Updated to v{update.Version}"), L.T("Opening it again…"));
            await Task.Delay(900);
            App.Exit();
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            SafeClose();
        }
        catch (Exception ex)
        {
            Logger.Error("LaunchWindow::RunUpdate", ex);
            _continueArgs = forwardArgs;
            Fail(L.F($"Couldn't update Blox Code. {Updater.Explain(ex)}"), L.T("You can keep going on this version; it'll try again next time."),
                L.T("Continue"), () => OnCancel(this, new RoutedEventArgs()), close: false);
        }
    }

    private async Task RunSoberInstallAsync(Action done)
    {
        try
        {
            await Sober.InstallAsync(new Progress<BootstrapProgress>(OnProgress), _cts.Token);
            Succeed(L.T("Sober is installed"));
            done();
            await Task.Delay(1400);
            SafeClose();
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            SafeClose();
        }
        catch (Exception ex)
        {
            Logger.Error("LaunchWindow::RunSoberInstall", ex);
            Fail(L.T("Couldn't install Sober"), Describe(ex), L.T("Close"), SafeClose, close: false);
        }
    }

    private async Task RunPreviewAsync()
    {
        try
        {
            foreach (string status in new[] { L.T("Looking for Sober"), L.T("Checking Sober's settings") })
            {
                OnProgress(new BootstrapProgress(BootstrapPhase.Checking, status));
                await Task.Delay(1200, _cts.Token);
            }
            for (int i = 0; i <= 100; i++)
            {
                string step = i < 55 ? L.T("Applying your Fast Flags") : L.T("Syncing mods");
                OnProgress(new BootstrapProgress(i < 55 ? BootstrapPhase.Downloading : BootstrapPhase.Installing, step, i / 100.0));
                await Task.Delay(45, _cts.Token);
            }
            OnProgress(new BootstrapProgress(BootstrapPhase.Launching, L.T("Starting Sober"), 1));
            await Task.Delay(900, _cts.Token);
            Succeed(L.T("That was the preview"), L.T("Nothing was opened."));
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void OnProgress(BootstrapProgress p)
    {
        if (_finished || _closed)
            return;
        Present(new OpeningState(p.Status, p.Detail ?? "",
            // From here on it is quick, and 100% would say that it is over.
            p.Phase is BootstrapPhase.Launching or BootstrapPhase.Done ? null : p.Fraction,
            p.Phase switch
            {
                BootstrapPhase.Installing => MascotMood.Work,
                BootstrapPhase.Launching or BootstrapPhase.Done => MascotMood.Happy,
                _ => MascotMood.Walk,
            }));
    }

    private void Present(OpeningState state)
    {
        if (state != _state)
            _still.Restart();
        _state = state;
        _view.Show(state);
    }

    private void Tick()
    {
        if (Store.Settings.AnimateMascot && WindowState != WindowState.Minimized)
            _view.Step();
        // A minute without anything new to show: say that it is still at it.
        if (!_finished && _still.Elapsed > TimeSpan.FromMinutes(1))
            _view.Show(_state with { Detail = L.T("It is taking longer than usual. You can leave it open.") });
    }

    private void Succeed(string message, string detail = "")
    {
        _finished = true;
        Present(new OpeningState(message, detail, 1, MascotMood.Happy, OpeningStage.Done));
        _view.Cancel.Content = L.T("Close");
    }

    /// <summary>What went wrong, what to do about it, and the first choice, on Enter.</summary>
    private void Fail(string message, string fix, string first, Action act, bool close = true)
    {
        _finished = true;
        Present(new OpeningState(message, fix, _state.Fraction, MascotMood.Sad, OpeningStage.Failed));
        FirstButton.Content = first;
        FirstButton.Click += (_, _) => act();
        FirstButton.IsDefault = true;
        CloseButton.IsVisible = close;
        Failure.IsVisible = true;

        // What went wrong and what to do may need more lines than the window has room for; past 520 they scroll.
        Root.Measure(new Size(Width, double.PositiveInfinity));
        Height = Math.Clamp(Math.Ceiling(Root.DesiredSize.Height), 300, 520);
        Root.InvalidateMeasure();
        FirstButton.Focus();
    }

    /// <summary>The same launch from the start, in a window of its own.</summary>
    private void Again(LaunchSettings launch)
    {
        Logger.Info("LaunchWindow::Again", "Trying the launch again");
        Store.Load();   // Settings may have been the problem, and may have been changed in the meantime.
        App.Show(ForLaunch(launch));
        SafeClose();
    }

    private static string Describe(Exception ex) => ex switch
    {
        SoberMissingException or SoberLaunchException or SoberConfigException => ex.Message,
        HttpRequestException { StatusCode: { } status } => L.F($"The server answered with an error ({(int)status}). Try again in a while."),
        HttpRequestException => L.T("No connection. Check your internet and try again."),
        TimeoutException timeout => timeout.Message,
        OperationCanceledException => L.T("The connection took too long. Check it and try again."),
        IOException io => L.F($"A file couldn't be written or read: {SafeFile.Explain(io)}"),
        _ => ex.Message,
    };

    private void SafeClose()
    {
        if (!_closed)
            Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e)
    {
        // A failed self-update shouldn't block the user: carry on with what they originally asked for.
        if (_continueArgs is { } args)
        {
            Updater.RunCopy(Paths.Process, args);
            _continueArgs = null;
        }

        _cts.Cancel();
        SafeClose();
    }

    private void OnOpenLog(object? sender, RoutedEventArgs e)
    {
        if (Logger.FilePath is not null)
            Shell.Open(Logger.FilePath, this);
    }

    private void OpenMenu()
    {
        App.OpenMenu();
        SafeClose();
    }
}
