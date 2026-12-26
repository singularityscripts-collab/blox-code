using System.Windows;
using System.Windows.Controls;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>The opening window without Bit: "Minimal" has a bar, "Terminal" writes it.</summary>
public partial class OpeningPlain : OpeningView
{
    private readonly bool _text;

    public OpeningPlain(LaunchTheme theme)
    {
        InitializeComponent();
        Localizer.Apply(this);
        _text = theme == LaunchTheme.Terminal;
    }

    public override double Tall => 220;
    public override Button Cancel => CancelButton;

    public override void Show(OpeningState state)
    {
        bool failed = state.Stage == OpeningStage.Failed;
        double? part = state.Stage == OpeningStage.Done ? 1 : state.Fraction;
        Title.Text = state.Stage == OpeningStage.Working && part is { } f ? $"{state.Title}, {(int)Math.Round(f * 100)}%" : state.Title;
        Title.ToolTip = state.Tip;
        Title.TextWrapping = failed ? TextWrapping.Wrap : TextWrapping.NoWrap;
        Title.SetResourceReference(TextBlock.ForegroundProperty, failed ? "Brush.Danger" : "Brush.Text");
        Detail.Text = state.Detail;
        Fix.Text = state.Detail;
        FixScroll.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
        Foot.Visibility = failed ? Visibility.Collapsed : Visibility.Visible;
        Bar.Visibility = !failed && !_text ? Visibility.Visible : Visibility.Collapsed;
        Bar.Value = part ?? 0;
        TextBar.Visibility = !failed && _text ? Visibility.Visible : Visibility.Collapsed;
        BarText.Text = BootstrapperWindow.Bar(part);
    }
}
