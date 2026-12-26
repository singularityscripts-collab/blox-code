using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>The picture of a switch: a brick with two studs in the manual, a square block in the level. The knob slides unless animations are off.</summary>
public sealed class SwitchGlyph : ThemedElement
{
    private static readonly Brush BrickLine = BitMascot.Frozen(Color.FromRgb(0x17, 0x21, 0x2B));

    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(
        nameof(IsOn), typeof(bool), typeof(SwitchGlyph), new FrameworkPropertyMetadata(false, (d, _) => ((SwitchGlyph)d).Slide()));
    public static readonly DependencyProperty IsHotProperty = DependencyProperty.Register(
        nameof(IsHot), typeof(bool), typeof(SwitchGlyph), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    // Where the knob is: 0 off, 1 on.
    private static readonly DependencyProperty PlaceProperty = DependencyProperty.Register(
        "Place", typeof(double), typeof(SwitchGlyph), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool IsOn { get => (bool)GetValue(IsOnProperty); set => SetValue(IsOnProperty, value); }
    /// <summary>The pointer is over the switch.</summary>
    public bool IsHot { get => (bool)GetValue(IsHotProperty); set => SetValue(IsHotProperty, value); }

    private void Slide()
    {
        double to = IsOn ? 1 : 0;
        // Only a switch flipped by hand slides; one set while its page is being made is just there.
        if (IsLoaded && Motion.Enabled)
            BeginAnimation(PlaceProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(120)));
        else
        {
            BeginAnimation(PlaceProperty, null);
            SetValue(PlaceProperty, to);
        }
        InvalidateVisual();
    }

    private static bool Level => ThemeManager.Style == AppStyle.Fase;

    protected override Size MeasureOverride(Size available) => new(52, Level ? 28 : 32);

    protected override void OnRender(DrawingContext dc)
    {
        double place = (double)GetValue(PlaceProperty);
        var track = Paint(IsOn ? "Brush.AccentFill" : "Brush.ToggleOff");
        if (Level)
        {
            dc.DrawGeometry(track, null, StyleBox.Notched(0, 0, 52, 28, 4, 4));
            double grow = IsHot ? 1 : 0;
            dc.DrawRectangle(Paint(IsOn ? "Brush.OnAccent" : "Brush.Knob"), null, new Rect(4 + 24 * place - grow, 4 - grow, 20 + 2 * grow, 20 + 2 * grow));
            return;
        }
        if (IsHot)
            dc.DrawRoundedRectangle(track, Line("Brush.BorderStrong", 1.5), new Rect(0.75, 4.75, 50.5, 24.5), 3, 3);
        else
            dc.DrawRoundedRectangle(track, null, new Rect(0, 4, 52, 26), 3, 3);
        DrawBrick(dc, Paint("Brush.Knob"), 4 + 22 * place, 3, 22, 18);
    }

    /// <summary>A brick from the front: two studs, 5 high, over a block.</summary>
    internal static void DrawBrick(DrawingContext dc, Brush fill, double x, double y, double width, double height)
    {
        var pen = new Pen(BrickLine, 1.5);
        pen.Freeze();
        double stud = Math.Round(width * 0.27);
        dc.DrawRectangle(fill, pen, new Rect(x + width * 0.16, y, stud, 5));
        dc.DrawRectangle(fill, pen, new Rect(x + width * 0.84 - stud, y, stud, 5));
        dc.DrawRectangle(fill, pen, new Rect(x, y + 5, width, height));
    }
}

/// <summary>The manual's slider handle: the switch's brick, smaller.</summary>
public sealed class BrickGlyph : ThemedElement
{
    protected override Size MeasureOverride(Size available) => new(18, 24);
    protected override void OnRender(DrawingContext dc) => SwitchGlyph.DrawBrick(dc, Paint("Brush.Knob"), 0.75, 0.75, 16.5, 16.5);
}

/// <summary>The tick of a check (or the dash of a half-checked one) on a 20 x 20 square: a stroke in the manual, squares in the level.</summary>
public sealed class CheckMark : ThemedElement
{
    private static readonly Geometry Tick = Geometry.Parse("M5.5,10.5 L8.5,13.5 L14.5,7"), Dash = Geometry.Parse("M5.5,10 L14.5,10");
    private static readonly Point[] TickSquares = { new(4, 8), new(8, 12), new(12, 4), new(12, 8) }, DashSquares = { new(4, 8), new(8, 8), new(12, 8) };

    public static readonly DependencyProperty IsDashProperty = DependencyProperty.Register(
        nameof(IsDash), typeof(bool), typeof(CheckMark), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool IsDash { get => (bool)GetValue(IsDashProperty); set => SetValue(IsDashProperty, value); }
    public string Colour { get; set; } = "Brush.OnAccent";

    protected override Size MeasureOverride(Size available) => new(20, 20);

    protected override void OnRender(DrawingContext dc)
    {
        if (ThemeManager.Style == AppStyle.Manual)
            dc.DrawGeometry(null, Line(Colour, 2.2), IsDash ? Dash : Tick);
        else
            foreach (var p in IsDash ? DashSquares : TickSquares)
                dc.DrawRectangle(Paint(Colour), null, new Rect(p, new Size(4, 4)));
    }
}
