using Avalonia;
using Avalonia.Animation;
using Avalonia.Media;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>The picture of a switch: a brick with two studs in the manual, a square block in the level. The knob slides unless animations are off.</summary>
public sealed class SwitchGlyph : ThemedElement
{
    static SwitchGlyph()
    {
        AffectsRender<SwitchGlyph>(IsHotProperty, PlaceProperty);
    }

    private static readonly IBrush BrickLine = BitMascot.Frozen(Color.FromRgb(0x17, 0x21, 0x2B));

    public static readonly StyledProperty<bool> IsOnProperty = AvaloniaProperty.Register<SwitchGlyph, bool>(nameof(IsOn), false);
    public static readonly StyledProperty<bool> IsHotProperty = AvaloniaProperty.Register<SwitchGlyph, bool>(nameof(IsHot), false);
    // Where the knob is: 0 off, 1 on.
    private static readonly StyledProperty<double> PlaceProperty = AvaloniaProperty.Register<SwitchGlyph, double>("Place", 0.0);

    public bool IsOn { get => GetValue(IsOnProperty); set => SetValue(IsOnProperty, value); }
    /// <summary>The pointer is over the switch.</summary>
    public bool IsHot { get => GetValue(IsHotProperty); set => SetValue(IsHotProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsOnProperty)
            return;
        // Only a switch flipped by hand slides; one set while its page is being made is just there.
        Transitions = IsLoaded && Motion.Enabled ? new Transitions { new DoubleTransition { Property = PlaceProperty, Duration = TimeSpan.FromMilliseconds(120) } } : null;
        SetValue(PlaceProperty, IsOn ? 1.0 : 0.0);
        InvalidateVisual();
    }

    private static bool Level => ThemeManager.Style == AppStyle.Fase;

    protected override Size MeasureOverride(Size available) => new(52, Level ? 28 : 32);

    public override void Render(DrawingContext dc)
    {
        double place = GetValue(PlaceProperty);
        var track = Paint(IsOn ? "Brush.AccentFill" : "Brush.ToggleOff");
        if (Level)
        {
            dc.DrawGeometry(track, null, StyleBox.Notched(0, 0, 52, 28, 4, 4));
            double grow = IsHot ? 1 : 0;
            dc.DrawRectangle(Paint(IsOn ? "Brush.OnAccent" : "Brush.Knob"), null, new Rect(4 + 24 * place - grow, 4 - grow, 20 + 2 * grow, 20 + 2 * grow));
            return;
        }
        if (IsHot)
            dc.DrawRectangle(track, Line("Brush.BorderStrong", 1.5), new Rect(0.75, 4.75, 50.5, 24.5), 3, 3);
        else
            dc.DrawRectangle(track, null, new Rect(0, 4, 52, 26), 3, 3);
        DrawBrick(dc, Paint("Brush.Knob"), 4 + 22 * place, 3, 22, 18);
    }

    /// <summary>A brick from the front: two studs, 5 high, over a block.</summary>
    private static void DrawBrick(DrawingContext dc, IBrush fill, double x, double y, double width, double height)
    {
        var pen = new Pen(BrickLine, 1.5);
        double stud = Math.Round(width * 0.27);
        dc.DrawRectangle(fill, pen, new Rect(x + width * 0.16, y, stud, 5));
        dc.DrawRectangle(fill, pen, new Rect(x + width * 0.84 - stud, y, stud, 5));
        dc.DrawRectangle(fill, pen, new Rect(x, y + 5, width, height));
    }
}

/// <summary>The tick of a check (or the dash of a half-checked one) on a 20 x 20 square: a stroke in the manual, squares in the level.</summary>
public sealed class CheckMark : ThemedElement
{
    static CheckMark()
    {
        AffectsRender<CheckMark>(IsDashProperty);
    }

    private static readonly Geometry Tick = Geometry.Parse("M5.5,10.5 L8.5,13.5 L14.5,7"), Dash = Geometry.Parse("M5.5,10 L14.5,10");
    private static readonly Geometry Steps = Geometry.Parse("M3,9 h4 v3 h3 v-3 h3 v-3 h4 v4 h-3 v3 h-3 v3 h-5 v-3 h-3 z"), Bar = Geometry.Parse("M4,8 h12 v4 h-12 z");

    public static readonly StyledProperty<bool> IsDashProperty = AvaloniaProperty.Register<CheckMark, bool>(nameof(IsDash), false);

    public bool IsDash { get => GetValue(IsDashProperty); set => SetValue(IsDashProperty, value); }
    public string Colour { get; set; } = "Brush.OnAccent";

    protected override Size MeasureOverride(Size available) => new(20, 20);

    public override void Render(DrawingContext dc)
    {
        if (ThemeManager.Style == AppStyle.Manual)
            dc.DrawGeometry(null, Line(Colour, 2.2), IsDash ? Dash : Tick);
        else
            dc.DrawGeometry(Paint(Colour), null, IsDash ? Bar : Steps);
    }
}
