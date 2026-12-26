using System.Windows;
using System.Windows.Media;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>The outline of what the keyboard is on, a little outside of it. Used by the Focus.Ring styles in Styles.xaml.</summary>
public sealed class FocusRing : ThemedElement
{
    /// <summary>The colour's key: Brush.Focus on pages, Brush.OnFrame on the window's frame.</summary>
    public string Colour { get; set; } = "Brush.Focus";

    protected override void OnRender(DrawingContext dc)
    {
        double line = ThemeManager.Style == AppStyle.Fase ? 3 : 2, radius = ThemeManager.Style == AppStyle.Fase ? 0 : 6;
        double out_ = 2 + line / 2;
        dc.DrawRoundedRectangle(null, Line(Colour, line), new Rect(-out_, -out_, ActualWidth + 2 * out_, ActualHeight + 2 * out_), radius, radius);
    }
}
