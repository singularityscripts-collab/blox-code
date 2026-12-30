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
        _part = double.IsNaN(part) ? 0 : Math.Clamp(part, 0, 1);
        Height = 4;
        IsHitTestVisible = false;
    }

    public override void Render(DrawingContext dc)
    {
        double corner = ThemeManager.Style == AppStyle.Fase ? 0 : 2;
        dc.DrawRectangle(Paint("Brush.ToggleOff"), null, new Rect(Bounds.Size), corner, corner);
        if (_part > 0)
            dc.DrawRectangle(Paint("Brush.AccentFill"), null, new Rect(0, 0, Bounds.Width * _part, Bounds.Height), corner, corner);
    }
}
