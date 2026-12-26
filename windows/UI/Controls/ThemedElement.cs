using System.Windows;
using System.Windows.Media;

namespace BloxCode.UI;

/// <summary>
/// An element that draws itself with the palette's colours. It asks for them by key while drawing,
/// and is drawn again when the theme or the accent colour changes.
/// </summary>
public abstract class ThemedElement : FrameworkElement
{
    /// <summary>The resource <see cref="ThemeManager"/> replaces whenever colours change.</summary>
    public const string StampKey = "Theme.Stamp";

    private static readonly DependencyProperty StampProperty = DependencyProperty.Register(
        "Stamp", typeof(object), typeof(ThemedElement), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    protected ThemedElement() => SetResourceReference(StampProperty, StampKey);

    protected Brush Paint(string key) => TryFindResource(key) as Brush ?? Brushes.Magenta;

    protected Pen Line(string key, double thickness)
    {
        var pen = new Pen(Paint(key), thickness) { LineJoin = PenLineJoin.Round };
        if (pen.CanFreeze)
            pen.Freeze();
        return pen;
    }

    /// <summary>Rounded to whole device pixels, so an edge is as sharp at 125% as at 100%.</summary>
    internal static double Snap(double value, double scale) => value <= 0 ? 0 : Math.Max(1, Math.Round(value * scale)) / scale;
}
