using Avalonia;
using Avalonia.Media;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>The outline of what the keyboard is on, a little outside of it. Used by the Focus.Ring templates in Controls.axaml.</summary>
public sealed class FocusRing : ThemedElement
{
    /// <summary>The colour's key: Brush.Focus on pages, Brush.OnFrame on the window's frame.</summary>
    public string Colour { get; set; } = "Brush.Focus";

    public override void Render(DrawingContext dc)
    {
        double line = ThemeManager.Style == AppStyle.Fase ? 3 : 2, radius = ThemeManager.Style == AppStyle.Fase ? 0 : 6;
        double out_ = 2 + line / 2;
        dc.DrawRectangle(null, Line(Colour, line), new Rect(-out_, -out_, Bounds.Width + 2 * out_, Bounds.Height + 2 * out_), radius, radius);
    }
}
