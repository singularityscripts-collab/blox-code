using System.Windows;
using System.Windows.Controls;

namespace BloxCode.UI;

/// <summary>The frame of "Manual de montar".</summary>
public partial class ManualShell : ShellFrame
{
    private string _status = "";

    public ManualShell(MainWindow window) : base(window)
    {
        InitializeComponent();
        Localizer.Apply(this);
    }

    public override ContentControl PageHost => Host;
    protected override BitMascot Mascot => BrandMascot;

    public override void SetStatus(string text, string? details)
    {
        _status = text;
        Status.ToolTip = details;
        FitStatus();
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        FitStatus();
        FitTabs();
    }

    /// <summary>In a low window the tabs get lower too, or the last pages would be out of sight.</summary>
    private void FitTabs()
    {
        bool low = ActualHeight is > 0 and < 604;
        Nav.Margin = new Thickness(0, low ? 12 : 24, 0, 0);
        foreach (var tab in Nav.Children.OfType<RadioButton>())
        {
            bool small = tab.Tag is "Appearance" or "Behaviour" or "About";
            tab.Height = small ? low ? 32 : 36 : low ? 44 : 52;
            if (tab == NavAppearance)
                tab.Margin = new Thickness(0, low ? 12 : 24, 0, 4);
        }
    }

    private void FitStatus() => Status.Text = ActualWidth is > 0 and < 980 ? Short(_status) : _status;

    public override void SetMaximized(bool maximized) => MaximizeButton.Content = maximized ? "\uE923" : "\uE922";
}
