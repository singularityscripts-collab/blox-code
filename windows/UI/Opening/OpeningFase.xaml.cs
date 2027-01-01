using System.Windows;
using System.Windows.Controls;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>The opening window in "Fase do Bit".</summary>
public partial class OpeningFase : OpeningView
{
    private const double Start = 20, Way = 380, Stride = 8;
    private double _at;      // How far along the way he is, in pixels.
    private int _towards = 1;
    private bool _paces;

    public OpeningFase()
    {
        InitializeComponent();
        Localizer.Apply(this);
        Bit.IsAnimated = Store.Settings.AnimateMascot;
        Fireworks.Sky.Ground = 152;
    }

    private int _quarters;   // Of the way, each with its firework on New Year's Eve.

    private void Toast(bool arrived)
    {
        int quarters = arrived ? 5 : (int)(_at / Way * 4);
        if (!ThemeManager.IsNewYear || quarters <= _quarters)
            return;
        Fireworks.Refresh();
        for (int i = _quarters; i < quarters; i++)
            Fireworks.Sky.Launch(arrived ? 120 + 70 * i : 70 + 110 * i, 64 + 16 * (i % 2), (Burst)(i % 3), arrived ? 4 * i : 0);
        _quarters = quarters;
        Fireworks.Refresh();
    }

    public override Button Cancel => CancelButton;

    public override void Show(OpeningState state)
    {
        bool failed = state.Stage == OpeningStage.Failed, working = state.Stage == OpeningStage.Working;
        bool figure = working && state.Fraction is not null;
        Title.Text = state.Title;
        Title.ToolTip = state.Tip;
        Title.TextWrapping = failed ? TextWrapping.Wrap : TextWrapping.NoWrap;
        Title.SetResourceReference(TextBlock.ForegroundProperty, failed ? "Brush.Danger" : "Brush.Text");
        Detail.Text = state.Detail;
        Detail.Visibility = state.Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Figure.Visibility = figure ? Visibility.Visible : Visibility.Collapsed;
        Figure.Text = $"{(int)Math.Round((state.Fraction ?? 0) * 100)}%";
        Cross.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Visibility = failed ? Visibility.Collapsed : Visibility.Visible;
        Words.VerticalAlignment = failed ? VerticalAlignment.Top : VerticalAlignment.Center;

        if (Bit.Mood != state.Mood)
            Bit.Mood = state.Mood;
        bool arrived = state.Stage == OpeningStage.Done || state.Mood == MascotMood.Happy;
        _paces = working && !arrived && state.Fraction is null && state.Mood == MascotMood.Walk;
        if (arrived)
            _at = Way;
        else if (state.Fraction is { } part)
            _at = part * Way;   // When it failed, where he stopped.
        if (arrived || state.Fraction is not null)
            Toast(arrived);
        Scene.Free = failed ? double.NaN : 284;
        // Only a download with a known size leaves something still to grow.
        Scene.Grown = !arrived && state.Fraction is not null ? Math.Floor((Start + _at + 48) / 8) * 8 : double.PositiveInfinity;
        Place();
    }

    public override void Step()
    {
        if (!_paces)
            return;
        _at += _towards * Stride;
        if (_at >= Way || _at <= 0)
            (_at, _towards) = (Math.Clamp(_at, 0, Way), -_towards);
        Place();
    }

    private void Place() => Canvas.SetLeft(Bit, Start + Math.Floor(_at / 2) * 2);
}
