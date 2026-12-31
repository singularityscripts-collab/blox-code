using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BloxCode.Core;

namespace BloxCode.UI;

public partial class BootstrapperWindow : Window
{
    private LaunchSettings? _launch;
    private readonly CancellationTokenSource _cts = new();
    private readonly DispatcherTimer _ticker = new() { Interval = TimeSpan.FromMilliseconds(130) };
    private readonly OpeningView _view = OpeningView.For(Store.Settings.LaunchTheme);

    private OpeningState _state = new(L.T("Connecting to Roblox"));
    private readonly Stopwatch _still = Stopwatch.StartNew();   // Since what is shown last changed.
    private bool _finished;
    private bool _closed;
    private Bootstrapper? _starting;   // While it works.

    /// <summary>Real launch.</summary>
    public BootstrapperWindow(LaunchSettings launch) : this()
    {
        _launch = launch;
        Loaded += async (_, _) => await RunAsync();
    }

    /// <summary>Preview mode for the Appearance page: plays a fake download, launches nothing.</summary>
    public static BootstrapperWindow Preview(Window owner)
    {
        var window = new BootstrapperWindow { Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        window.Loaded += async (_, _) => await window.RunPreviewAsync();
        return window;
    }

    /// <summary>Self-update: download the new Blox Code, restart into it with the same arguments.</summary>
    public static BootstrapperWindow ForUpdate(UpdateInfo update, string[] forwardArgs)
    {
        var window = new BootstrapperWindow();
        window.Loaded += (_, _) => window.Update(update, forwardArgs);
        return window;
    }

    /// <summary>While Blox Code asks for a newer version; <see cref="Launch"/> or <see cref="Update"/> goes on in the same window.</summary>
    public static BootstrapperWindow ForSearch()
    {
        var window = new BootstrapperWindow();
        window.Present(new OpeningState(L.T("Looking for a newer Blox Code")));
        return window;
    }

    /// <summary>Closed, or on its way out: "Cancel" was chosen.</summary>
    public bool IsClosed => _closed || _cts.IsCancellationRequested;

    public async void Launch(LaunchSettings launch)
    {
        _launch = launch;
        Present(new OpeningState(L.T("Connecting to Roblox")));
        await RunAsync();
    }

    public async void Update(UpdateInfo update, string[] forwardArgs)
    {
        SetVersion($"Blox Code {Updater.Current} → {update.Version}");
        await RunUpdateAsync(update, forwardArgs);
    }

    private async Task RunUpdateAsync(UpdateInfo update, string[] forwardArgs)
    {
        try
        {
            var progress = new Progress<(long Done, long Total)>(p => Downloaded(p.Total > 0 ? (double)p.Done / p.Total : null, Size(p.Done, p.Total)));
            void Downloaded(double? fraction, string detail) => Present(new OpeningState(L.T("Updating Blox Code"), detail, Fraction: fraction));

            Downloaded(null, "");
            string exe = await Updater.DownloadAsync(App.Http, update, progress, _cts.Token);

            Present(new OpeningState(L.T("Updating Blox Code"), Mood: MascotMood.Work));
            Updater.LaunchUpgrade(exe, forwardArgs);
            Succeed(L.F($"Updated to v{update.Version}"), L.T("Opening it again..."));
            await Task.Delay(900);
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            SafeClose();
        }
        catch (Exception ex)
        {
            Logger.Error("BootstrapperWindow::RunUpdate", ex);
            Fail(L.F($"Couldn't update Blox Code. {Updater.Explain(ex)}"), L.T("You can keep going on this version; it'll try again next time."));
            _continueArgs = forwardArgs;
            ShowFailure(L.T("Continue"), (_, _) => OnCancel(this, new RoutedEventArgs()));
        }
    }

    private string[]? _continueArgs;

    private BootstrapperWindow()
    {
        InitializeComponent();
        Localizer.Apply(this);
        ThemeManager.ApplyChrome(this);
        ViewHost.Content = _view;
        Height = _view.Tall;
        _view.Cancel.Click += OnCancel;
        SetVersion($"Blox Code {App.Version}", Store.Settings.Channel);
        Present(_state);

        _ticker.Tick += (_, _) => Tick();
        _ticker.Start();
        Closing += (_, e) =>
        {
            // First, so that Roblox either sees it and doesn't open, or was already past the point of stopping.
            _cts.Cancel();
            if (_starting is not { PastStopping: true })
                return;
            // Roblox is opening all the same: out of sight, but what follows the game still has to start.
            e.Cancel = true;
            Hide();
        };
        Closed += (_, _) => { _closed = true; _ticker.Stop(); _cts.Cancel(); };
    }

    private void SetVersion(string text, string? details = null) => _view.SetVersion(text, details);

    /// <summary>[██████░░░░…] for the Terminal theme; dots when the size isn't known yet.</summary>
    public static string Bar(double? fraction, int width = 32) => fraction is { } f
        ? "[" + new string('█', (int)Math.Round(Math.Clamp(f, 0, 1) * width)) + new string('░', width - (int)Math.Round(Math.Clamp(f, 0, 1) * width)) + "]"
        : "[" + new string('·', width) + "]";

    private void SafeClose()
    {
        if (!_closed)
            Close();
    }

    private async Task RunAsync()
    {
        // Only one bootstrapper at a time; a second launch waits (however long a slow first install
        // takes, or until Cancel) and then finds Roblox up to date.
        using var gate = new LaunchGate(LaunchGate.Launch, _cts.Token);
        if (await Task.WhenAny(gate.Entered, Task.Delay(200)) != gate.Entered)
            Present(new OpeningState(L.T("Waiting for another Blox Code launch to finish"), Mood: MascotMood.Idle));

        try
        {
            if (!await gate.Entered)
                throw new OperationCanceledException();
            var progress = new Progress<BootstrapProgress>(OnProgress);
            var bootstrapper = _starting = new Bootstrapper(App.Http, _launch!, progress);
            try
            {
                await Task.Run(() => bootstrapper.RunAsync(_cts.Token));
            }
            finally
            {
                _starting = null;
                // Let a queued launch start now rather than after our closing animation.
                gate.Dispose();
            }

            SetVersion($"Blox Code {App.Version}", $"{Store.State.Channel}, {bootstrapper.VersionGuid}");
            string app = _launch!.Mode == LaunchMode.Studio ? "Roblox Studio" : "Roblox";
            Succeed(_launch.NoLaunch ? L.F($"{app} is up to date") : L.F($"{app} is running"));
            if (bootstrapper.LaunchedAt is { } launchedAt && ActivityWatcher.IsWanted)
                WatchRoblox(launchedAt);
            await Task.Delay(1400);
            // The player registers roblox: links for itself as it starts; with no watcher this is the last chance to take them back.
            if (!_launch.NoLaunch)
                Installer.ReclaimLinksFromRoblox();
            SafeClose();
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            SafeClose();
        }
        catch (Exception ex)
        {
            Logger.Error("BootstrapperWindow::Run", ex);
            if (_cts.IsCancellationRequested)
            {
                SafeClose();   // Nobody is waiting for it any more.
                return;
            }
            var problem = LaunchProblem.From(ex, FreeSpace());
            Fail(problem.What, problem.Fix);
            ShowFailure(L.T("Try again"), OnRetry);
            // A network or Roblox failure may be Roblox's own outage: ask its status page and say so.
            if (ex is not IOException and not PinnedVersionGoneException)
                _ = AddRobloxStatusAsync();
        }
    }

    private async Task AddRobloxStatusAsync()
    {
        string? note = RobloxStatus.Explain(await RobloxStatus.GetAsync(App.Http, CancellationToken.None));
        if (note is null)
            return;
        Logger.Info("BootstrapperWindow::Fail", note);
        Present(_state with { Detail = _state.Detail + "\n\n" + note });
        FitHeight();
    }

    private static long? FreeSpace()
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Paths.Base))!).AvailableFreeSpace; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>Keeps Blox Code running in the background (no window) until Roblox closes, for Discord and the server notice.</summary>
    private static void WatchRoblox(DateTime launchedAt)
    {
        var app = Application.Current;
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var dispatcher = app.Dispatcher;
        // Signing out or shutting down mid-game ends this process without its usual goodbye.
        var companion = new PlayCompanion();
        app.SessionEnding += (_, _) =>
        {
            Optimizer.RestorePlayChanges();
            companion.Dispose();
        };
        Task.Run(() => ActivityWatcher.RunAsync(App.Http, launchedAt,
                notice => dispatcher.BeginInvoke(() => ToastWindow.Show(notice)),
                note => dispatcher.BeginInvoke(() => NoteWindow.Show(note, overGame: true))))
            .ContinueWith(_ => dispatcher.BeginInvoke(() =>
            {
                companion.Dispose();
                App.ExitOnceUnused(app);
            }));
    }

    private async Task RunPreviewAsync()
    {
        var steps = new (string Status, double? Fraction)[]
        {
            (L.T("Connecting to Roblox"), null), (L.T("Checking for updates"), null),
        };
        try
        {
            foreach (var (status, fraction) in steps)
            {
                OnProgress(new BootstrapProgress(BootstrapPhase.Checking, status, fraction));
                await Task.Delay(2400, _cts.Token);
            }
            for (int i = 0; i <= 100; i++)
            {
                string package = i < 55 ? "RobloxApp.zip" : i < 80 ? "content-textures2.zip" : "extracontent-luapackages.zip";
                OnProgress(new BootstrapProgress(BootstrapPhase.Downloading, L.F($"Downloading {package}"), i / 100.0, Size((long)(i * 1.24 * 1048576), 124L * 1048576) + L.F($", {5.2:0.0} MB/s")));
                await Task.Delay(45, _cts.Token);
            }
            OnProgress(new BootstrapProgress(BootstrapPhase.Installing, L.T("Applying your tweaks")));
            await Task.Delay(900, _cts.Token);
            Succeed(L.T("That is how it looks"), L.T("Nothing was downloaded or opened."));
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>"44.6 MB of 124 MB".</summary>
    private static string Size(long done, long total) => L.F($"{done / 1048576.0:0.0} MB of {total / 1048576.0:0} MB");

    private void OnProgress(BootstrapProgress p)
    {
        if (_finished)
            return;
        bool downloading = p.Phase == BootstrapPhase.Downloading;
        string app = _launch?.Mode == LaunchMode.Studio ? "Roblox Studio" : "Roblox";
        Present(new OpeningState(
            // Which of its packages is coming down matters to nobody but who looks for it.
            downloading ? L.F($"Downloading {app}") : p.Phase == BootstrapPhase.Checking ? L.T("Checking for updates") : p.Status,
            p.Detail ?? "", downloading || p.Phase == BootstrapPhase.Checking ? p.Status : null,
            // From here on it is quick, and 100% would say that it is over.
            p.Phase is BootstrapPhase.Launching or BootstrapPhase.Done ? null : p.Fraction,
            p.Phase switch
            {
                BootstrapPhase.Installing => MascotMood.Work,
                BootstrapPhase.Launching or BootstrapPhase.Done => MascotMood.Happy,
                _ => MascotMood.Walk,
            }));

        TaskbarItemInfo ??= new System.Windows.Shell.TaskbarItemInfo();
        TaskbarItemInfo.ProgressState = p.Fraction is null
            ? System.Windows.Shell.TaskbarItemProgressState.Indeterminate
            : System.Windows.Shell.TaskbarItemProgressState.Normal;
        TaskbarItemInfo.ProgressValue = p.Fraction ?? 0;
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
        Present(new OpeningState(message, detail, Fraction: 1, Mood: MascotMood.Happy, Stage: OpeningStage.Done));
        _view.Cancel.Content = L.T("Close");
        if (TaskbarItemInfo is not null)
            TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.None;
    }

    /// <param name="message">What happened.</param>
    /// <param name="fix">What to do about it.</param>
    private void Fail(string message, string fix)
    {
        _finished = true;
        Present(new OpeningState(message, fix, Fraction: _state.Fraction, Mood: MascotMood.Sad, Stage: OpeningStage.Failed));
        if (TaskbarItemInfo is not null)
            TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.Error;
    }

    /// <summary>The buttons under what went wrong, the first choice on Enter. "Close" and the report are for a launch that failed.</summary>
    private void ShowFailure(string first, RoutedEventHandler action)
    {
        RetryButton.Content = first;
        RetryButton.Click += action;
        RetryButton.IsDefault = true;
        CloseButton.Visibility = ReportButton.Visibility = _launch is null ? Visibility.Collapsed : Visibility.Visible;
        Failure.Visibility = Visibility.Visible;
        FitHeight();
        RetryButton.Focus();
    }

    /// <summary>What went wrong and what to do may need more lines than the window has room for; past 520 they scroll.</summary>
    private void FitHeight()
    {
        Root.Measure(new Size(Width, double.PositiveInfinity));
        double middle = Top + Height / 2;
        Height = Math.Clamp(Math.Ceiling(Root.DesiredSize.Height), _view.Tall, 520);
        Top = Math.Max(0, middle - Height / 2);
        Root.InvalidateMeasure();
    }

    /// <summary>The same launch from the start, in a window of its own.</summary>
    private void OnRetry(object sender, RoutedEventArgs e)
    {
        Logger.Info("BootstrapperWindow::Retry", "Trying the launch again");
        // Settings may have been the problem, and may have been changed in the meantime.
        Store.Load();
        var again = new BootstrapperWindow(_launch!);
        Application.Current.MainWindow = again;
        again.Show();
        SafeClose();
    }

    private async void OnSaveReport(object sender, RoutedEventArgs e)
    {
        ReportButton.IsEnabled = false;
        await Shell.SaveReportAsync(this);
        ReportButton.IsEnabled = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e)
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

    private void OnOpenLog(object sender, RoutedEventArgs e)
    {
        if (Logger.FilePath is not null)
            Shell.Open(Logger.FilePath, this);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            OnCancel(sender, e);
    }
}
