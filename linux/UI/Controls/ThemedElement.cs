using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace BloxCode.Linux.UI;

/// <summary>
/// An element that draws itself with the palette's colours. It asks for them by key while drawing,
/// and is drawn again when the theme or the accent colour changes.
/// </summary>
public abstract class ThemedElement : Control
{
    protected ThemedElement()
    {
        ResourcesChanged += (_, _) => InvalidateVisual();
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    protected IBrush Paint(string key) => this.TryFindResource(key, ActualThemeVariant, out object? found) && found is IBrush brush ? brush : Brushes.Magenta;

    protected Pen Line(string key, double thickness) => new(Paint(key), thickness, lineJoin: PenLineJoin.Round);

    /// <summary>Rounded to whole device pixels, so an edge is as sharp at 125% as at 100%.</summary>
    internal static double Snap(double value, double scale) => value <= 0 ? 0 : Math.Max(1, Math.Round(value * scale)) / scale;

    internal static double Scale(Visual of) => TopLevel.GetTopLevel(of)?.RenderScaling ?? 1;
}
