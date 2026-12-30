using Avalonia;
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
        SizeChanged += (_, _) =>
        {
            FitStatus();
            FitTabs();
        };
    }

    /// <summary>In a low window the tabs get lower too, or the last pages would be out of sight.</summary>
    private void FitTabs()
    {
        bool low = Bounds.Height is > 0 and < 604;
        Nav.Margin = new Thickness(0, low ? 12 : 24, 0, 0);
        foreach (var tab in Tabs)
        {
            bool small = tab.Tag is "Appearance" or "Behaviour" or "About";
            tab.Height = small ? low ? 32 : 36 : low ? 44 : 52;
            if (tab.Tag is "Appearance")
                tab.Margin = new Thickness(0, low ? 12 : 24, 0, 4);
        }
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
