using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BloxCode.Core;
using BloxCode.UI.Pages;

namespace BloxCode.UI;

public partial class MainWindow : Window
{
    private readonly Dictionary<string, Func<UserControl>> _pages;
    private readonly bool _ready;
    private string _page;

    /// <summary>The frame of the style on screen, with the menu.</summary>
    public ShellFrame Shell { get; }

    public MainWindow(string page = "Home")
    {
        _pages = new()
        {
            ["Home"] = () => HomePage.For(this),
            ["Stats"] = () => new StatsPage(this),
            ["Tools"] = () => new ToolsPage(this),
            ["FastFlags"] = () => new FastFlagsPage(this),
            ["Optimize"] = () => new OptimizePage(this),
            ["Mods"] = () => new ModsPage(this),
            ["Appearance"] = () => new AppearancePage(this),
            ["Behaviour"] = () => new BehaviourPage(this),
            ["About"] = () => new AboutPage(),
        };

        InitializeComponent();
        Localizer.Apply(this);
        Shell = ThemeManager.IsLevel ? new FaseShell(this) : new ManualShell(this);
        Root.Child = Shell;
        ThemeManager.ApplyChrome(this);
        // With large scaling a small screen has less room than the window wants.
        var screen = SystemParameters.WorkArea;
        (MinWidth, MinHeight) = (Math.Min(MinWidth, screen.Width), Math.Min(MinHeight, screen.Height));
        (Width, Height) = (Math.Min(Width, screen.Width), Math.Min(Height, screen.Height));

        // The first page is just there; the ones opened from now on come in with the entrance.
        _page = page;
        Navigate(page);
        Shell.Show(_pages[page]());
        _ready = true;

        RefreshMascots();
        RefreshFooter();
        SourceInitialized += (_, _) => App.MarkMenu(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        Closing += (_, _) =>
        {
            KeepTyped(this);
            Store.SaveSettings();
        };
        Closed += (_, _) =>
        {
            if (!_reopening)
                App.MenuClosed();
        };
        Store.SettingsNotSaved += TellNotSaved;
        Store.SettingsSaved += SavedAgain;
        Closed += (_, _) =>
        {
            Store.SettingsNotSaved -= TellNotSaved;
            Store.SettingsSaved -= SavedAgain;
        };
        JumpLists.Refresh();
        Loaded += async (_, _) => await TellOfChangedGamesAsync();
    }

    /// <summary>How a notice of this window is shown.</summary>
    public static Action<Notice> Tell { get; set; } = ToastWindow.Show;

    private static bool _toldNotSaved;

    private static void SavedAgain() => _toldNotSaved = false;

    /// <summary>Once, not at every change: with a full disk none of them would be saved.</summary>
    private void TellNotSaved() => Dispatcher.BeginInvoke(() =>
    {
        if (_toldNotSaved)
            return;
        _toldNotSaved = true;
        Tell(new Notice(L.T("Your changes weren't saved"),
            L.T("The disk may be full, or another program is using the settings file. Blox Code tries again at your next change.")));
    });

    /// <summary>A box hands over its text when it loses the focus, which closing with Alt+F4 doesn't do.</summary>
    internal static void KeepTyped(DependencyObject window) => FocusManager.SetFocusedElement(window, null);

    /// <summary>Opens a page as if its tab was clicked.</summary>
    public void Navigate(string page)
    {
        if (Shell.Tabs.FirstOrDefault(t => (string)t.Tag == page) is { } tab)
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

    /// <summary>The games marked on the Tools page that changed since the last time.</summary>
    private static async Task TellOfChangedGamesAsync()
    {
        try
        {
            if (await GameWatch.CheckAsync(App.Http, now: false, CancellationToken.None) is { Count: > 0 } fresh)
            {
                var (title, body) = GameWatch.Describe(fresh);
                Tell(new Notice(title, body));
            }
        }
        catch (Exception ex) { Logger.Warn("MainWindow::ChangedGames", ex.Message); }
    }

    private bool _reopening;

    /// <summary>
    /// The same window made again, on the given page (or the one that is open): how a new language or
    /// another style reaches everything in it.
    /// </summary>
    public void Reopen(string? page = null)
    {
        var next = new MainWindow(page ?? _page) { WindowStartupLocation = WindowStartupLocation.Manual };
        var place = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        (next.Left, next.Top, next.Width, next.Height) = (place.Left, place.Top, place.Width, place.Height);
        next.WindowState = WindowState;
        _reopening = true;   // The menu is still open, only in another window.
        Application.Current.MainWindow = next;
        // This one stays under it until there is something to see there: no gap between the two. It no longer answers.
        IsHitTestVisible = false;
        PreviewKeyDown += (_, e) => e.Handled = true;
        void Leave(Window drawn)
        {
            if (drawn != next)
                return;
            ThemeManager.Drawn -= Leave;
            Close();
        }
        ThemeManager.Drawn += Leave;
        next.Show();
    }

    /// <summary>Shows a sub-page (e.g. the Fast Flag editor) without changing the selected tab.</summary>
    public void ShowPage(UserControl page)
    {
        Store.SaveSettings();
        Shell.Show(page);
        Motion.EnterPage(page);
    }

    public void RefreshFooter()
    {
        string? version = Store.State.VersionGuid;
        Shell.SetStatus(version is not null ? L.T("Roblox is ready.") : L.T("Roblox isn't downloaded yet. It downloads the first time you play."), version);
    }

    public void RefreshMascots() => Shell.RefreshMascot();

    /// <summary>Like <see cref="LaunchRoblox"/>, for Roblox Studio.</summary>
    public void LaunchStudio()
    {
        Store.SaveSettings();
        var window = new BootstrapperWindow(LaunchSettings.ForStudio());
        Application.Current.MainWindow = window;
        window.Show();
        Close();
    }

    /// <summary>Hides the menu, runs the bootstrapper and closes once Roblox has started.</summary>
    public void LaunchRoblox(string robloxArgs = "")
    {
        Store.SaveSettings();
        var bootstrapper = new BootstrapperWindow(LaunchSettings.ForPlayer(robloxArgs));
        Application.Current.MainWindow = bootstrapper;
        bootstrapper.Show();
        Close();
    }

    /// <summary>Asks first, then opens Roblox downloading all of it again.</summary>
    public void ReinstallRoblox()
    {
        if (!MessageDialog.Ask(this, L.T("Reinstall Roblox?"), L.T("Blox Code downloads all of Roblox again now and opens it."), L.T("Reinstall now"), L.T("Cancel")))
            return;
        Store.State.ForceReinstall = true;
        Store.SaveState();
        LaunchRoblox();
    }

    /// <summary>Ctrl+1 to Ctrl+9 open the pages in the menu's order.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        int index = e.Key is >= Key.D1 and <= Key.D9 ? e.Key - Key.D1 : e.Key is >= Key.NumPad1 and <= Key.NumPad9 ? e.Key - Key.NumPad1 : -1;
        if (Keyboard.Modifiers != ModifierKeys.Control || index < 0 || index >= Shell.Tabs.Count)
            return;
        Shell.Tabs[index].IsChecked = true;
        e.Handled = true;
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        // A chromeless maximized window overhangs the screen by the resize border; pad it back in.
        bool maximized = WindowState == WindowState.Maximized;
        Root.Margin = maximized ? new Thickness(7) : new Thickness(0);
        Shell.SetMaximized(maximized);
    }
}
