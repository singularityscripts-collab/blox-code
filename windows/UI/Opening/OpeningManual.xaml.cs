using System.Windows;
using System.Windows.Controls;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>The opening window in "Manual de montar".</summary>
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

    public override void SetVersion(string text, string? details) => (Version.Text, Version.ToolTip) = (text, details);

    public override void Show(OpeningState state)
    {
        bool failed = state.Stage == OpeningStage.Failed, done = state.Stage == OpeningStage.Done;
        bool figure = state.Fraction is not null && state.Stage == OpeningStage.Working;
        Title.Text = state.Title;
        Title.ToolTip = state.Tip;
        Detail.Text = state.Detail;
        Figure.Visibility = figure ? Visibility.Visible : Visibility.Collapsed;
        Figure.Text = $"{(int)Math.Round((state.Fraction ?? 0) * 100)}%";
        // Without a number, the words take its place.
        Title.FontSize = figure || failed ? 20 : 30;
        Title.LineHeight = figure || failed ? 25 : 35;
        Title.MaxHeight = failed ? double.PositiveInfinity : 3 * Title.LineHeight + 2;
        Title.SetResourceReference(TextBlock.ForegroundProperty, failed ? "Brush.Danger" : "Brush.Text");
        Detail.FontSize = failed ? 14.5 : 15;
        Detail.Margin = new Thickness(0, failed ? 6 : 0, 18, 0);
        Tick.Visibility = done ? Visibility.Visible : Visibility.Collapsed;
        Cross.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
        Foot.Visibility = failed ? Visibility.Collapsed : Visibility.Visible;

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
    }

    public override void Step()
    {
        if (!_loops)
            return;
        _step = (_step + 1) % (BitMascot.Rows + Pause);
        Model.Rows = Math.Min(_step, BitMascot.Rows);
    }
}
