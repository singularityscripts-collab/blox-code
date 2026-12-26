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

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => FitStatus();

    private void FitStatus() => Status.Text = ActualWidth is > 0 and < 980 ? Short(_status) : _status;

    public override void SetMaximized(bool maximized) => MaximizeButton.Content = maximized ? "\uE923" : "\uE922";
}
