using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>
/// The box behind every control, shaped by the style on screen: rounded corners in the manual, corners
/// missing a square in the pixel level. A <see cref="Lip"/> is the thicker bottom of a level's button,
/// which goes away while it is pressed.
/// </summary>
public class StyleBox : Decorator
{
    private const FrameworkPropertyMetadataOptions Render = FrameworkPropertyMetadataOptions.AffectsRender;

    public static readonly DependencyProperty BackgroundProperty = DependencyProperty.Register(
        nameof(Background), typeof(Brush), typeof(StyleBox), new FrameworkPropertyMetadata(null, Render));
    public static readonly DependencyProperty BorderBrushProperty = DependencyProperty.Register(
        nameof(BorderBrush), typeof(Brush), typeof(StyleBox), new FrameworkPropertyMetadata(null, Render));
    public static readonly DependencyProperty BorderThicknessProperty = DependencyProperty.Register(
        nameof(BorderThickness), typeof(double), typeof(StyleBox), new FrameworkPropertyMetadata(0.0, Render));
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(StyleBox), new FrameworkPropertyMetadata(double.NaN, Render));
    public static readonly DependencyProperty NotchProperty = DependencyProperty.Register(
        nameof(Notch), typeof(double), typeof(StyleBox), new FrameworkPropertyMetadata(double.NaN, Render));
    public static readonly DependencyProperty LipProperty = DependencyProperty.Register(
        nameof(Lip), typeof(double), typeof(StyleBox), new FrameworkPropertyMetadata(0.0, Render | FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty LipBrushProperty = DependencyProperty.Register(
        nameof(LipBrush), typeof(Brush), typeof(StyleBox), new FrameworkPropertyMetadata(null, Render));
    public static readonly DependencyProperty IsPressedProperty = DependencyProperty.Register(
        nameof(IsPressed), typeof(bool), typeof(StyleBox), new FrameworkPropertyMetadata(false, Render | FrameworkPropertyMetadataOptions.AffectsArrange));
    public static readonly DependencyProperty PaddingProperty = DependencyProperty.Register(
        nameof(Padding), typeof(Thickness), typeof(StyleBox), new FrameworkPropertyMetadata(new Thickness(), FrameworkPropertyMetadataOptions.AffectsMeasure));

    public Brush? Background { get => (Brush?)GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public Brush? BorderBrush { get => (Brush?)GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }
    public double BorderThickness { get => (double)GetValue(BorderThicknessProperty); set => SetValue(BorderThicknessProperty, value); }
    /// <summary>Corner radius; left out, the style's own (4, or none in the level).</summary>
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }
    /// <summary>Size of the square missing from each corner; left out, the style's own (none, or 4 in the level).</summary>
    public double Notch { get => (double)GetValue(NotchProperty); set => SetValue(NotchProperty, value); }
    /// <summary>Height of the strip along the bottom. The content sits above it.</summary>
    public double Lip { get => (double)GetValue(LipProperty); set => SetValue(LipProperty, value); }
    public Brush? LipBrush { get => (Brush?)GetValue(LipBrushProperty); set => SetValue(LipBrushProperty, value); }
    /// <summary>The face goes down over the lip; without one, only the content moves, by a pixel.</summary>
    public bool IsPressed { get => (bool)GetValue(IsPressedProperty); set => SetValue(IsPressedProperty, value); }
    public Thickness Padding { get => (Thickness)GetValue(PaddingProperty); set => SetValue(PaddingProperty, value); }

    protected override Size MeasureOverride(Size constraint)
    {
        double w = Padding.Left + Padding.Right, h = Padding.Top + Padding.Bottom + Lip;
        if (Child is null)
            return new Size(w, h);
        Child.Measure(new Size(Math.Max(0, constraint.Width - w), Math.Max(0, constraint.Height - h)));
        return new Size(Child.DesiredSize.Width + w, Child.DesiredSize.Height + h);
    }

    protected override Size ArrangeOverride(Size size)
    {
        double down = !IsPressed ? 0 : Lip > 0 ? Lip : 1;
        Child?.Arrange(new Rect(Padding.Left, Padding.Top + down,
            Math.Max(0, size.Width - Padding.Left - Padding.Right), Math.Max(0, size.Height - Padding.Top - Padding.Bottom - Lip)));
        return size;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = RenderSize.Width, h = RenderSize.Height, scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (w <= 0 || h <= 0)
            return;
        bool level = ThemeManager.Style == AppStyle.Fase;
        double radius = double.IsNaN(Radius) ? level ? 0 : 4 : Radius;
        double notch = ThemedElement.Snap(double.IsNaN(Notch) ? level ? 4 : 0 : Notch, scale);
        double lip = ThemedElement.Snap(Lip, scale), line = ThemedElement.Snap(BorderBrush is null ? 0 : BorderThickness, scale);

        if (notch <= 0)
        {
            var pen = line > 0 ? new Pen(BorderBrush, line) : null;
            dc.DrawRoundedRectangle(Background, pen, new Rect(line / 2, line / 2, Math.Max(0, w - line), Math.Max(0, h - line)), radius, radius);
            return;
        }

        double top = 0;
        if (lip > 0 && IsPressed)
            (top, lip) = (lip, 0);
        if (lip > 0)
            dc.DrawGeometry(LipBrush, null, Notched(0, top, w, h, notch, notch));
        if (line > 0)
        {
            dc.DrawGeometry(BorderBrush, null, Notched(0, top, w, h - lip, notch, lip > 0 ? 0 : notch));
            dc.DrawGeometry(Background, null, Notched(line, top + line, w - line, h - lip - line, notch, lip > 0 ? 0 : notch));
        }
        else
            dc.DrawGeometry(Background, null, Notched(0, top, w, h - lip, notch, lip > 0 ? 0 : notch));
    }

    /// <summary>A rectangle without its corner squares: <paramref name="n"/> wide at the top, <paramref name="b"/> at the bottom.</summary>
    internal static Geometry Notched(double l, double t, double r, double bottom, double n, double b)
    {
        if (r - l < 2 * Math.Max(n, b) || bottom - t < n + b)
            return new RectangleGeometry(new Rect(l, t, Math.Max(0, r - l), Math.Max(0, bottom - t)));
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(new Point(l + n, t), isFilled: true, isClosed: true);
            Point[] rest =
            {
                new(r - n, t), new(r - n, t + n), new(r, t + n), new(r, bottom - b), new(r - b, bottom - b), new(r - b, bottom),
                new(l + b, bottom), new(l + b, bottom - b), new(l, bottom - b), new(l, t + n), new(l + n, t + n),
            };
            g.PolyLineTo(rest, isStroked: false, isSmoothJoin: false);
        }
        shape.Freeze();
        return shape;
    }
}
