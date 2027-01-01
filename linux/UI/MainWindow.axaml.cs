using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using BloxCode.Core;
using BloxCode.Linux.Platform;
using BloxCode.Linux.Runtime;
using BloxCode.Linux.UI.Pages;

namespace BloxCode.Linux.UI;

public partial class MainWindow : Window
{
    private readonly Dictionary<string, Func<Control>> _pages;
    private readonly bool _ready;
    private string _page;
    private bool _reopening;

    /// <summary>The frame of the style on screen, with the menu.</summary>
    public ShellFrame Shell { get; }

    public MainWindow() : this("Home") { }

    public MainWindow(string page)
    {
        _pages = new()
        {
            ["Home"] = () => HomePage.For(this),
            ["FastFlags"] = () => new FastFlagsPage(this),
            ["Mods"] = () => new ModsPage(this),
            ["Sober"] = () => new SoberPage(this),
            ["Stats"] = () => new StatsPage(this),
            ["Tools"] = () => new ToolsPage(this),
            ["Appearance"] = () => new AppearancePage(this),
            ["Behaviour"] = () => new BehaviourPage(this),
            ["About"] = () => new AboutPage(),
        };

        InitializeComponent();

        Localizer.Apply(this);
        Shell = ThemeManager.IsLevel ? new FaseShell(this) : new ManualShell(this);
        Root.Children.Insert(0, Shell);
        Chrome.AddResizeGrips(this, Root);

        // The first page is just there; the ones opened from now on come in with the entrance.
        _page = page;
        Navigate(page);
        Shell.Show(_pages[page]());
        _ready = true;

        RefreshMascots();
        RefreshFooter();
        Closing += (_, _) =>
        {
            FocusManager?.ClearFocus();   // A box hands over its text when it loses the focus.
            Store.SaveSettings();
        };
        Store.SaveProblemChanged += OnSaveProblem;
        Closed += (_, _) =>
        {
            Store.SaveProblemChanged -= OnSaveProblem;
            _said?.Stop();
            if (!_reopening)
                App.MenuClosed();
        };
        Opened += async (_, _) =>
        {
            if (Store.SaveProblem is not null)
                OnSaveProblem();
            await TellOfChangedGamesAsync();
        };
        AddHandler(KeyDownEvent, OnKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    /// <summary>The games marked on the Tools page that changed since the last time.</summary>
    private static async Task TellOfChangedGamesAsync()
    {
        try
        {
            if (await GameWatch.CheckAsync(App.Http, now: false, CancellationToken.None) is { Count: > 0 } fresh)
            {
                var (title, body) = GameWatch.Describe(fresh);
                SoberActivity.Notify(title, body, false);
            }
        }
        catch (Exception ex) { Logger.Warn("MainWindow::ChangedGames", ex.Message); }
    }

    /// <summary>Opens a page as if its tab was clicked.</summary>
    public void Navigate(string page)
    {
        if (Shell.Tabs.FirstOrDefault(t => (string?)t.Tag == page) is { } tab)
            tab.IsChecked = true;
    }

    /// <summary>Puts a page of the menu on screen; its tab is the one selected.</summary>
    internal void Open(string page)
    {
        if (!_ready || !_pages.TryGetValue(page, out var create))
            return;
        _page = page;
        ShowPage(create());
    }

    /// <summary>The same window made again on the given page: how another style reaches everything in it.</summary>
    public MainWindow Reopen(string page)
    {
        var next = new MainWindow(page) { WindowStartupLocation = WindowStartupLocation.Manual, Position = Position };
        if (WindowState == WindowState.Normal)
            (next.Width, next.Height) = (Bounds.Width, Bounds.Height);
        next.WindowState = WindowState;
        _reopening = true;   // The menu is still open, only in another window.
        next.ShowSober(_sober);
        next.Show();         // Before closing this one: the app ends with its last window.
        Close();
        return next;
    }

    /// <summary>Shows a sub-page (e.g. the Fast Flag editor) without changing the selected tab.</summary>
    public void ShowPage(Control page)
    {
        Store.SaveSettings();
        Shell.Show(page);
        Motion.EnterPage(page);
    }

    private SoberStatus? _sober;
    private DispatcherTimer? _said;

    /// <summary>What Home found out about Sober, for the line at the bottom.</summary>
    public void ShowSober(SoberStatus? sober)
    {
        _sober = sober;
        RefreshFooter();
    }

    public void RefreshFooter()
    {
        if (Store.SaveProblem is { } problem)
        {
            Shell.SetStatus(L.F($"Your settings aren't being saved. {problem}"), L.F($"Version {Updater.Current}"));
            return;
        }
        bool installed = DesktopIntegration.IsInstalled;
        int flags = Store.Settings.FastFlags.Count, mods = ModSync.ListMods().Count;
        string sober = _sober?.State switch
        {
            SoberState.Installed => " " + (_sober.Version is { } version ? L.F($"Sober {version} on {Distro.Current.Name}, with") : L.F($"Sober is ready on {Distro.Current.Name}, with"))
                + " " + (flags == 1 ? L.T("1 Fast Flag") : L.F($"{flags} Fast Flags")) + " " + (mods == 1 ? L.T("and 1 mod.") : L.F($"and {mods} mods.")),
            SoberState.NotInstalled => L.F($" Sober isn't installed on {Distro.Current.Name} yet."),
            SoberState.NoFlatpak => L.F($" Flatpak isn't installed on {Distro.Current.Name}."),
            _ => L.F($" Running on {Distro.Current.Name}."),
        };
        Shell.SetStatus((installed ? L.T("Blox Code opens Roblox links.") : L.T("Blox Code isn't installed yet.")) + sober,
            L.F($"Version {Updater.Current}") + (installed ? "" : L.T(", portable")));
    }

    private static bool _toldOfSaving;

    /// <summary>A switch that turns but isn't saved looks as if it had been: it is said once in the middle of the window, and in the footer until it is solved.</summary>
    private void OnSaveProblem() => Dispatcher.UIThread.Post(async () =>
    {
        if (!IsVisible)
            return;
        RefreshFooter();
        if (Store.SaveProblem is not { } problem || _toldOfSaving)
            return;
        _toldOfSaving = true;
        await MessageDialog.ShowAsync(this, L.T("Your settings aren't being saved"),
            L.F($"{problem} What you change counts until Blox Code closes, and every change tries again to save it all."));
    });

    /// <summary>Says something in the line at the bottom for a while: that a change was saved.</summary>
    public void Say(string text)
    {
        Shell.SetStatus(text, L.F($"Version {Updater.Current}"));
        _said?.Stop();
        _said = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _said.Tick += (_, _) =>
        {
            _said.Stop();
            RefreshFooter();
        };
        _said.Start();
    }

    public void RefreshMascots() => Shell.RefreshMascot();

    /// <summary>Hides the menu, runs the launch window and closes once Sober has started.</summary>
    public void LaunchRoblox(string robloxArgs = "")
    {
        Store.SaveSettings();
        App.Show(LaunchWindow.ForLaunch(LaunchSettings.ForPlayer(robloxArgs)));
        Close();
    }

    /// <summary>Ctrl+1 to Ctrl+9 open the pages in the menu's order.</summary>
    private void OnKey(object? sender, KeyEventArgs e)
    {
        int index = e.Key is >= Key.D1 and <= Key.D9 ? e.Key - Key.D1 : e.Key is >= Key.NumPad1 and <= Key.NumPad9 ? e.Key - Key.NumPad1 : -1;
        if (e.KeyModifiers != KeyModifiers.Control || index < 0 || index >= Shell.Tabs.Count)
            return;
        Shell.Tabs[index].IsChecked = true;
        e.Handled = true;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != WindowStateProperty || Shell is null)
            return;
        bool maximized = WindowState == WindowState.Maximized;
        Edge.IsVisible = !maximized;
        Shell.SetMaximized(maximized);
    }
}
