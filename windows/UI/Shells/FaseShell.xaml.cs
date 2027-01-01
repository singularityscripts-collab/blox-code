using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>The frame of "Fase do Bit".</summary>
public partial class FaseShell : ShellFrame
{
    public FaseShell(MainWindow window) : base(window)
    {
        InitializeComponent();
        Localizer.Apply(this);
        _more = new[] { NavStats, NavAppearance, NavBehaviour, NavAbout };
        foreach (var tab in Tabs)
            tab.Checked += (_, _) => FitMenu();
        FitMenu();
        foreach (var words in new[] { BandTitle, BandIntro })
            words.SizeChanged += (_, _) => Dispatcher.BeginInvoke(MarkWords, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Tells the scene where the band's words end.</summary>
    private void MarkWords()
    {
        if (Band.Visibility == Visibility.Visible && PresentationSource.FromVisual(this) is not null)
            Sky.Words = new[] { BandTitle, BandIntro }.Where(t => t.IsVisible).Select(t => t.TranslatePoint(new Point(t.ActualWidth, 0), Sky).X).DefaultIfEmpty(0).Max();
    }

    private readonly RadioButton[] _more;   // The tabs that go into the menu.

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => FitMenu();

    /// <summary>What the menu and the title's strip can afford at this size.</summary>
    private void FitMenu()
    {
        bool folded = ActualWidth < 1300, narrow = ActualWidth < 980, close = ActualWidth < 1120, low = ActualHeight < 600;
        Brand.Margin = new Thickness(narrow ? 24 : 40, 0, narrow ? 16 : 28, 0);
        foreach (var tab in Tabs)
        {
            tab.Padding = new Thickness(close ? 10 : 14, 0, close ? 10 : 14, 0);
            tab.Margin = new Thickness(0, 0, close ? 0 : 4, 0);
        }
        foreach (var tab in _more)
            tab.Visibility = folded && (tab != NavStats || narrow) ? Visibility.Collapsed : Visibility.Visible;
        More.Visibility = folded ? Visibility.Visible : Visibility.Collapsed;
        var open = _more.FirstOrDefault(t => t.IsChecked == true && t.Visibility != Visibility.Visible);
        MoreText.Text = open?.Content as string ?? L.T("Setup");
        More.Style = (Style)Resources[open is null ? "MoreButton" : "MoreButton.Open"];

        // Too low for the row at the bottom: what it does goes into the menu.
        bool foot = ActualHeight is 0 or >= 580;
        FootRow.Height = new GridLength(foot ? 40 : 0);
        Foot.Visibility = foot ? Visibility.Visible : Visibility.Collapsed;
        if (!foot)
            More.Visibility = Visibility.Visible;

        Band.Height = low ? 64 : 92;
        BandMascot.Unit = low ? 4 : 5;
        // In line with the page under it, and Bit beside the ipê.
        Band.Margin = new Thickness(Math.Max(40, Math.Floor((ActualWidth - 1120) / 2)), 0, 160, 0);
        BandIntro.Visibility = low ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnMore(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = More, Placement = PlacementMode.Bottom, VerticalOffset = 6 };
        if (NavAbout.Visibility != Visibility.Visible)
            foreach (var tab in _more.Where(t => t.Visibility != Visibility.Visible))
            {
                var item = new MenuItem { Header = tab.Content, IsCheckable = true, IsChecked = tab.IsChecked == true };
                item.Click += (_, _) => tab.IsChecked = true;
                menu.Items.Add(item);
            }
        if (Foot.Visibility != Visibility.Visible)
        {
            if (menu.Items.Count > 0)
                menu.Items.Add(new Separator());
            foreach (var (text, action) in new (string, RoutedEventHandler)[] { (L.T("Open Studio"), OnStudio), (L.T("Reinstall Roblox"), OnReinstall) })
            {
                var item = new MenuItem { Header = text };
                item.Click += action;
                menu.Items.Add(item);
            }
        }
        menu.IsOpen = true;
    }

    public override ContentControl PageHost => Host;

    /// <summary>Home is a whole scene, with the ground further down; every other page starts right under the grass.</summary>
    public override void Show(UserControl page)
    {
        base.Show(page);
        bool home = page is Pages.HomeFase;
        GrassRow.Height = new GridLength(home ? 0 : 8);
        Tufts.Visibility = home ? Visibility.Collapsed : Visibility.Visible;
        FootSoil.Visibility = Tufts.Visibility;
    }
    protected override BitMascot Mascot => BandMascot;

    public override void SetStatus(string text, string? details)
    {
        Status.Text = text;
        Status.ToolTip = details;
    }

    public override void ShowBand(PageBand? band)
    {
        Band.Visibility = Sky.Visibility = band is null ? Visibility.Collapsed : Visibility.Visible;
        if (band is not null && ThemeManager.IsNewYear)
            Greet();
        BandMascot.Mood = Tabs.FirstOrDefault(t => t.IsChecked == true)?.Tag switch
        {
            "Optimize" or "Tools" => MascotMood.Work,
            "Stats" when GameHistory.Load().Count > 0 => MascotMood.Happy,
            _ => MascotMood.Idle,
        };
        BandTitle.Text = band?.Title ?? "";
        BandIntro.Text = band?.Description ?? "";
    }

    /// <summary>On New Year's Eve each page opens with one small firework, away from its title.</summary>
    private void Greet() => Dispatcher.BeginInvoke(() =>
    {
        if (Band.Visibility != Visibility.Visible || ActualWidth < 980)
            return;
        Fireworks.Sky.Ground = Sky.ActualHeight - 20;
        Fireworks.Refresh();
        Fireworks.Sky.Launch(Math.Floor(ActualWidth * .72), 64, Burst.Ring);
        Fireworks.Refresh();
    }, System.Windows.Threading.DispatcherPriority.Loaded);

    public override void SetMaximized(bool maximized) => MaximizeButton.Content = maximized ? "\uE923" : "\uE922";
}
