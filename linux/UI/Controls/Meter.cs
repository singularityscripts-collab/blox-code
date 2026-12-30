using Avalonia;
using Avalonia.Media;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>A thin bar with a part of it filled: how full a server is, how much one game was played beside the others.</summary>
public sealed class Meter : ThemedElement
{
    private readonly double _part;

    /// <param name="part">How much of it is filled, 0 to 1.</param>
    public Meter(double part)
    {
        Shown = _part = double.IsNaN(part) ? 0 : Math.Clamp(part, 0, 1);
        Height = 4;
        IsHitTestVisible = false;
    }

    /// <summary>How much of it is drawn: on the way to its part, or that.</summary>
    internal double Shown { get; private set; }

    /// <summary>Goes from another part to its own.</summary>
    internal void Fill(double from, int delay)
    {
        if (from != _part)
            Motion.Run(this, delay, 220, t =>
            {
                Shown = t >= 1 ? _part : from + (_part - from) * t;
                InvalidateVisual();
            });
    }

    public override void Render(DrawingContext dc)
    {
        double corner = ThemeManager.Style == AppStyle.Fase ? 0 : 2;
        dc.DrawRectangle(Paint("Brush.ToggleOff"), null, new Rect(Bounds.Size), corner, corner);
        double wide = Bounds.Width * Shown;
        if (Shown != _part)
            wide = Motion.Step(wide);
        if (wide > 0)
            dc.DrawRectangle(Paint("Brush.AccentFill"), null, new Rect(0, 0, wide, Bounds.Height), corner, corner);
    }
}
