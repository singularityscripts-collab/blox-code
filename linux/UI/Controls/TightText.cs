using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace BloxCode.Linux.UI;

/// <summary>
/// Large text on lines lower than the font's own. A plain TextBlock takes all of the difference from under
/// the letters and cuts them; here they move up by their share of it, as in the Windows app.
/// </summary>
public sealed class TightText : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);

    public TightText() => ClipToBounds = false;

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        var metrics = new Typeface(FontFamily, FontStyle, FontWeight).GlyphTypeface.Metrics;
        double em = FontSize / metrics.DesignEmHeight, above = -metrics.Ascent * em, natural = above + (metrics.Descent + metrics.LineGap) * em;
        double up = LineHeight < natural ? above * (1 - LineHeight / natural) : 0;
        base.RenderTextLayout(context, new Point(origin.X, origin.Y - up));
    }
}
