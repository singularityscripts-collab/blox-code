using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>The launch window in "Manual de montar".</summary>
public partial class OpeningManual : OpeningView
{
    private const int Pause = 6;   // Steps he stays finished before being built again.
    private bool _loops;
    private int _step;

    public OpeningManual()
    {
        InitializeComponent();
        Localizer.Apply(this);
    }

    public override Button Cancel => CancelButton;
    public override Control Bar => Header;

    public override void SetVersion(string text)
    {
        Version.Text = text;
        ToolTip.SetTip(Version, text);
    }

    public override void Show(OpeningState state)
    {
        bool failed = state.Stage == OpeningStage.Failed, done = state.Stage == OpeningStage.Done;
        bool figure = state.Fraction is not null && state.Stage == OpeningStage.Working;
        Heading.Text = state.Title;
        Detail.Text = state.Detail;
        Figure.IsVisible = figure;
        Figure.Text = $"{(int)Math.Round((state.Fraction ?? 0) * 100)}%";
        // Without a number, the words take its place.
        Heading.FontSize = figure || failed ? 20 : 30;
        Heading.LineHeight = figure || failed ? 25 : 35;
        Heading.MaxLines = failed ? 0 : 3;
        Res.BindBrush(Heading, TextBlock.ForegroundProperty, failed ? "Brush.Danger" : "Brush.Text");
        Detail.FontSize = failed ? 14.5 : 15;
        Detail.Margin = new Thickness(0, failed ? 6 : 0, 18, 0);
        Tick.IsVisible = done;
        Cross.IsVisible = failed;
        Foot.IsVisible = !failed;

        Model.Mood = state.Mood;
        bool whole = state.Stage != OpeningStage.Working || state.Mood is MascotMood.Work or MascotMood.Happy;
        bool loops = !whole && state.Fraction is null;
        if (loops && !_loops)
            (_step, Model.Rows) = (0, 0);
        _loops = loops;
        if (whole)
            Model.Rows = BitMascot.Rows;
        else if (state.Fraction is { } part)
            Model.Build(part);
        else if (!Store.Settings.AnimateMascot)
            Model.Rows = BitMascot.Rows;   // Nothing would put him together.
    }

    public override void Step()
    {
        if (!_loops)
            return;
        _step = (_step + 1) % (BitMascot.Rows + Pause);
        Model.Rows = Math.Min(_step, BitMascot.Rows);
    }
}
