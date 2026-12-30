using Avalonia;
using Avalonia.Media;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>A day of the chart before there is anything in it: the manual's dashed outline of a part that is missing, or a block of earth.</summary>
public sealed class EmptyDay : ThemedElement
{
    public const double Tall = 64;

    protected override Size MeasureOverride(Size available) => new(0, Tall);

    public override void Render(DrawingContext dc)
    {
        if (ThemeManager.Style == AppStyle.Fase)
        {
            dc.DrawRectangle(Paint("Brush.SurfaceAlt"), null, new Rect(Bounds.Size));
            return;
        }
        var line = new Pen(Paint("Brush.BorderStrong"), 1.5, new DashStyle(new double[] { 4, 3 }, 0));
        dc.DrawRectangle(Paint("Draw.Ghost"), line, new Rect(0.75, 0.75, Math.Max(0, Bounds.Width - 1.5), Math.Max(0, Bounds.Height - 1.5)), 4, 4);
    }
}
