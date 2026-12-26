using System.Windows;
using System.Windows.Media;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>A day of the chart before there is anything in it: the manual's dashed outline of a part that is missing, or a block of earth.</summary>
public sealed class EmptyDay : ThemedElement
{
    public const double Tall = 64;

    protected override Size MeasureOverride(Size available) => new(0, Tall);

    protected override void OnRender(DrawingContext dc)
    {
        if (ThemeManager.Style == AppStyle.Fase)
        {
            dc.DrawRectangle(Paint("Brush.SurfaceAlt"), null, new Rect(RenderSize));
            return;
        }
        var line = new Pen(Paint("Brush.BorderStrong"), 1.5) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) };
        dc.DrawRoundedRectangle(Paint("Draw.Ghost"), line, new Rect(0.75, 0.75, Math.Max(0, RenderSize.Width - 1.5), Math.Max(0, RenderSize.Height - 1.5)), 4, 4);
    }
}
