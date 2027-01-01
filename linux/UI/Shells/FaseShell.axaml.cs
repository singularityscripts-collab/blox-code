using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>The frame of "Fase do Bit".</summary>
public partial class FaseShell : ShellFrame
{
    private readonly RadioButton[] _more;   // The tabs that go into the menu.

    public FaseShell(MainWindow window) : base(window)
    {
        InitializeComponent();
        Localizer.Apply(this);
        Chrome.MakeDragArea(window, TitleBar);
        _more = new[] { NavStats, NavAppearance, NavBehaviour, NavAbout };
        foreach (var tab in Tabs)
            tab.IsCheckedChanged += (_, _) => FitMenu();
        SizeChanged += (_, _) => FitMenu();
        FitMenu();
    }

    /// <summary>What the menu and the title's strip can afford at this size.</summary>
    private void FitMenu()
    {
        double width = Bounds.Width, height = Bounds.Height;
        bool folded = width < 1300, narrow = width < 980, close = width < 1120, low = height is > 0 and < 600;
        Brand.Margin = new Thickness(narrow ? 24 : 40, 0, narrow ? 16 : 28, 0);
        foreach (var tab in Tabs)
        {
            tab.Padding = new Thickness(close ? 10 : 14, 0);
            tab.Margin = new Thickness(0, 0, close ? 0 : 4, 0);
        }
        foreach (var tab in _more)
            tab.IsVisible = !folded || tab == NavStats && !narrow;
        More.IsVisible = folded;
        var open = _more.FirstOrDefault(t => t.IsChecked == true && !t.IsVisible);
        MoreText.Text = open?.Content as string ?? L.T("Setup");
        Avalonia.Automation.AutomationProperties.SetName(More, open is null ? L.T("Setup") : L.F($"Setup, {open.Content}"));
        More.Classes.Set("open", open is not null);

        bool foot = height is 0 or >= 580;   // The version is also on About.
        Rows.RowDefinitions[3].Height = new GridLength(foot ? 40 : 0);
        Foot.IsVisible = foot;

        Band.Height = low ? 64 : 92;
        BandMascot.Unit = low ? 4 : 5;
        // In line with the page under it, and Bit beside the ipê.
        Band.Margin = new Thickness(Math.Max(40, Math.Floor((width - 1120) / 2)), 0, 160, 0);
        BandIntro.IsVisible = !low;
    }

    private void OnMore(object? sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft, VerticalOffset = 6 };
        foreach (var tab in _more.Where(t => !t.IsVisible))
        {
            var item = new MenuItem { Header = tab.Content, ToggleType = MenuItemToggleType.Radio, IsChecked = tab.IsChecked == true };
            item.Click += (_, _) => tab.IsChecked = true;
            menu.Items.Add(item);
        }
        menu.ShowAt(More);
    }

    public override ContentControl PageHost => Host;

    /// <summary>Home is a whole scene, with the ground further down; every other page starts right under the grass.</summary>
    public override void Show(Control page)
    {
        base.Show(page);
        bool home = page is Pages.HomeFase;
        Rows.RowDefinitions[1].Height = new GridLength(home ? 0 : 8);
        Tufts.IsVisible = FootSoil.IsVisible = !home;
    }

    protected override BitMascot Mascot => BandMascot;

    public override void SetStatus(string text, string version)
    {
        Status.Text = text;
        Version.Text = version;
        ToolTip.SetTip(Status, text);
    }

    public override void ShowBand(PageBand? band)
    {
        Band.IsVisible = Sky.IsVisible = band is not null;
        if (band is not null && ThemeManager.IsNewYear)
            Greet();
        BandMascot.Mood = PageHost.Content is Pages.FastFlagsPage or Pages.FastFlagEditorPage or Pages.ToolsPage ? MascotMood.Work
            : PageHost.Content is Pages.StatsPage && GameHistory.Load().Count > 0 ? MascotMood.Happy : MascotMood.Idle;
        BandTitle.Text = band?.Title ?? "";
        BandIntro.Text = band?.Description ?? "";
    }

    /// <summary>On New Year's Eve each page opens with one small firework, away from its title.</summary>
    private void Greet() => Dispatcher.UIThread.Post(() =>
    {
        if (!Band.IsVisible || Bounds.Width < 980)
            return;
        Fireworks.Sky.Ground = Sky.Bounds.Height - 20;
        Fireworks.Refresh();
        Fireworks.Sky.Launch(Math.Floor(Bounds.Width * .72), 64, Burst.Ring);
        Fireworks.Refresh();
    }, DispatcherPriority.Loaded);

    public override void SetMaximized(bool maximized) => SetMaximized(MaximizeButton, MaximizeIcon, maximized);
}
