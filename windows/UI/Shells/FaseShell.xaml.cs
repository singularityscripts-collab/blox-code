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
        _more = new[] { NavAppearance, NavBehaviour, NavAbout };
        foreach (var tab in Tabs)
            tab.Checked += (_, _) => FitMenu();
        FitMenu();
    }

    private readonly RadioButton[] _more;   // The tabs that go into the menu.

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => FitMenu();

    /// <summary>What the menu and the title's strip can afford at this size.</summary>
    private void FitMenu()
    {
        bool folded = ActualWidth < 1240, narrow = ActualWidth < 980, low = ActualHeight < 600;
        Brand.Margin = new Thickness(narrow ? 24 : 40, 0, narrow ? 16 : 28, 0);
        foreach (var tab in Tabs)
        {
            tab.Padding = new Thickness(narrow ? 10 : 14, 0, narrow ? 10 : 14, 0);
            tab.Margin = new Thickness(0, 0, narrow ? 0 : 4, 0);
        }
        foreach (var tab in _more)
            tab.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
        More.Visibility = folded ? Visibility.Visible : Visibility.Collapsed;
        var open = _more.FirstOrDefault(t => t.IsChecked == true);
        MoreText.Text = open?.Content as string ?? L.T("Setup");
        More.Style = (Style)Resources[open is null ? "MoreButton" : "MoreButton.Open"];

        Band.Height = low ? 64 : 92;
        BandMascot.Unit = low ? 4 : 5;
        BandIntro.Visibility = low ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnMore(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = More, Placement = PlacementMode.Bottom, VerticalOffset = 6 };
        foreach (var tab in _more)
        {
            var item = new MenuItem { Header = tab.Content, IsCheckable = true, IsChecked = tab.IsChecked == true };
            item.Click += (_, _) => tab.IsChecked = true;
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    public override ContentControl PageHost => Host;
    protected override BitMascot Mascot => BandMascot;

    public override void SetStatus(string text, string? details)
    {
        Status.Text = text;
        Status.ToolTip = details;
    }

    public override void ShowBand(PageBand? band)
    {
        Band.Visibility = band is null ? Visibility.Collapsed : Visibility.Visible;
        BandTitle.Text = band?.Title ?? "";
        BandIntro.Text = band?.Description ?? "";
    }

    public override void SetMaximized(bool maximized) => MaximizeButton.Content = maximized ? "\uE923" : "\uE922";
}
