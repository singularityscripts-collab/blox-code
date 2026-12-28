using Avalonia.Controls;

namespace BloxCode.Linux.UI;

/// <summary>The frame of "Manual de montar".</summary>
public partial class ManualShell : ShellFrame
{
    private string _status = "";

    public ManualShell(MainWindow window) : base(window)
    {
        InitializeComponent();
        Localizer.Apply(this);
        Chrome.MakeDragArea(window, TitleBar);
        Chrome.MakeDragArea(window, Brand);
        SizeChanged += (_, _) => FitStatus();
    }

    public override ContentControl PageHost => Host;
    protected override BitMascot Mascot => BrandMascot;

    public override void SetStatus(string text, string version)
    {
        _status = text;
        Version.Text = version;
        ToolTip.SetTip(Status, text);
        FitStatus();
    }

    private void FitStatus() => Status.Text = Bounds.Width is > 0 and < 900 ? Short(_status) : _status;

    public override void SetMaximized(bool maximized) => SetMaximized(MaximizeButton, MaximizeIcon, maximized);
}
