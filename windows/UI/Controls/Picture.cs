using System.Windows;
using System.Windows.Media;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>
/// The small drawings that tell what a row or a part of the PC is: cpu, ram, gpu, heat, ghost, clock,
/// disk, driver, power and folder. Outlined parts in the manual, 8 x 8 pixel maps in the level.
/// In XAML: <c>&lt;ui:Picture Kind="ram" Size="60" /&gt;</c>.
/// </summary>
public sealed class Picture : ThemedElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(Picture), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(Picture), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    /// <summary>Its height. Left out, the one for a row (40, or 32 in the level). The width follows; the level only takes whole pixels of 4, 8…</summary>
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    /// <summary>The drawing of that name for the style on screen; null when there is none (then the row has no picture).</summary>
    public static Picture? Draw(string name, double size = 0) => Drawings.ContainsKey(name) ? new Picture { Kind = name, Size = size, VerticalAlignment = VerticalAlignment.Top } : null;

    // The manual's drawings are laid out in boxes 60 high; the level's are maps of letters, see Pixels.
    private const double BoxHeight = 60;

    private static readonly Dictionary<string, (double Width, Action<Picture, DrawingContext, Pen> Manual, string Map)> Drawings = new()
    {
        ["cpu"] = (74, Cpu, ".w.ww.w./wggggggw/.gmmmmg./wgmwmmgw/wgmmmmgw/.gmmmmg./wggggggw/.w.ww.w."),
        ["ram"] = (92, Ram, "gggggggggg/gkkgkkgkkg/gkkgkkgkkg/gggggggggg/yyyy.yyyyy"),
        ["gpu"] = (88, Gpu, "s........./smmmmmmmmm/smkkkmkkkm/smkwkmkwkm/smkkkmkkkm/smmmmmmmmm/s.yyyyy..."),
        ["heat"] = (48, Heat, "...f..../...ff.../..fff.f./.fffffff/.ffyyfff/ffyyyyff/ffyyyyff/.ffyyff."),
        ["ghost"] = (52, Ghost, "..wwww../.wwwwww./wwkwwkww/wwkwwkww/wwwwwwww/wwwwwwww/wwwwwwww/w.ww.ww."),
        ["clock"] = (60, Clock, "..yyyy../.ywwwwy./ywwkwwwy/ywwkwwwy/ywwkkkwy/ywwwwwwy/.ywwwwy./..yyyy.."),
        ["disk"] = (68, Disk, "mmmmmmmm/mmwwwwmm/mwwwwwwm/mwwkkwwm/mwwkkwwm/mwwwwwwm/mmwwwwmm/mmmmmmgm"),
        ["driver"] = (60, Driver, "...yy.../...yy.../.yyyyyy./..yyyy../...yy.../g......g/gggggggg/gkggkggk"),
        ["power"] = (60, Power, "....yy../...yy.../..yy..../.yyyyyy./....yy../...yy.../..yy..../..y....."),
        ["folder"] = (72, Folder, "yyyy..../yyyyyyyy/oooooooo/yyyyyyyy/yyyyyyyy/yyyyyyyy/yyyyyyyy/oooooooo"),
    };

    private static bool Level => ThemeManager.Style == AppStyle.Fase;

    protected override Size MeasureOverride(Size available)
    {
        if (!Drawings.TryGetValue(Kind, out var drawing))
            return new Size();
        if (Level)
        {
            var rows = drawing.Map.Split('/');
            return new Size(rows.Max(r => r.Length) * Unit, 8 * Unit);
        }
        double height = Size > 0 ? Size : 40;
        return new Size(drawing.Width * height / BoxHeight, height);
    }

    private double Unit => Size > 0 ? Math.Max(4, Math.Floor(Size / 32) * 4) : 4;

    protected override void OnRender(DrawingContext dc)
    {
        if (!Drawings.TryGetValue(Kind, out var drawing))
            return;
        if (Level)
        {
            Pixels(dc, drawing.Map.Split('/'));
            return;
        }
        double k = RenderSize.Height / BoxHeight;
        dc.PushTransform(new ScaleTransform(k, k));
        drawing.Manual(this, dc, Ink(1.5 / k));   // Small or large, the lines are as thick.
        dc.Pop();
    }

    // ===== The level =====

    private void Pixels(DrawingContext dc, string[] rows)
    {
        double u = Unit, top = Math.Floor((8 - rows.Length) / 2.0) * u;
        for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < rows[y].Length; x++)
            {
                int start = x;
                while (x + 1 < rows[y].Length && rows[y][x + 1] == rows[y][start])
                    x++;
                if (rows[y][start] != '.')
                    dc.DrawRectangle(Pixel(rows[y][start]), null, new Rect(start * u, top + y * u, (x - start + 1) * u, u));
            }
    }

    private static readonly Brush Fire = Hex(0xFF9A3D), Yellow = Hex(0xFFC93D), Gold = Hex(0xD9951B), White = Hex(0xFFF3E3), Black = Hex(0x2B1512),
        Green = Hex(0x7FBF7A), Metal = Hex(0xC9D3DA), Steel = Hex(0x7E8C97), Chip = Hex(0x2B3843), Contacts = Hex(0xC99A1E), Flame = Hex(0xF08A3C), Paper = Hex(0xFFC928);

    private static Brush Pixel(char c) => c switch
    {
        'f' => Fire, 'y' => Yellow, 'o' => Gold, 'w' => White, 'k' => Black, 'g' => Green, 'm' => Metal, _ => Steel,
    };

    // ===== The manual =====

    private Pen Ink(double thickness) => Line("Brush.Ink", thickness);
    private void Board(DrawingContext dc, Rect front, Vector back, Pen ink) =>
        BitModel.Box(dc, front, back, Paint("Draw.Chip"), Paint("Draw.ChipTop"), Paint("Draw.ChipSide"), ink);
    private void Case(DrawingContext dc, Rect front, Vector back, Pen ink) =>
        BitModel.Box(dc, front, back, Paint("Draw.Metal"), Paint("Draw.MetalTop"), Paint("Draw.MetalSide"), ink);
    private static void Shape(DrawingContext dc, Brush? fill, Pen? pen, string path) => dc.DrawGeometry(fill, pen, Geometry.Parse(path));

    private static void Cpu(Picture p, DrawingContext dc, Pen ink)
    {
        p.Board(dc, new(6, 30, 42, 8), new(20, -20), ink);
        Shape(dc, p.Paint("Draw.Metal"), ink, "M22,24 L42,24 L52,14 L32,14 Z");
        for (int i = 0; i < 8; i++)
            dc.DrawLine(ink, new(10 + i * 5, 38), new(10 + i * 5, 44));
    }

    private static void Ram(Picture p, DrawingContext dc, Pen ink)
    {
        for (double x = 8; x < 76; x += 4.5)
            if (x is < 35 or > 41)
                dc.DrawRectangle(Contacts, null, new(x, 44, 3, 5.5));
        p.Board(dc, new(4, 18, 76, 26), new(6, -6), ink);
        for (int i = 0; i < 4; i++)
            dc.DrawRectangle(Chip, null, new(10 + i * 17, 24, 12, 12));
    }

    private static void Gpu(Picture p, DrawingContext dc, Pen ink)
    {
        p.Case(dc, new(6, 18, 64, 32), new(12, -10), ink);
        dc.DrawEllipse(Chip, null, new(38, 34), 12, 12);
        var blade = new Pen(p.Paint("Draw.Metal"), 3);
        Shape(dc, null, blade, "M38,30 V23 M41.5,36 L47.5,39.5 M34.5,36 L28.5,39.5");
        dc.DrawEllipse(p.Paint("Draw.Metal"), null, new(38, 34), 4, 4);
    }

    private static void Heat(Picture p, DrawingContext dc, Pen ink)
    {
        Shape(dc, Flame, ink, "M25,5 C28,16 41,21 41,37 C41,48 34,55 24,55 C14,55 7,48 7,38 C7,30 12,26 14,19 C17,22 18,25 18,28 C23,22 26,14 25,5 Z");
        Shape(dc, Paper, ink, "M25,31 C26,37 32,39 32,45 C32,50 28,53 24,53 C19,53 16,50 16,45 C16,40 21,38 25,31 Z");
    }

    private static void Ghost(Picture p, DrawingContext dc, Pen ink)
    {
        Shape(dc, p.Paint("Draw.MetalTop"), ink, "M8,53 V25 C8,14 16,6 26,6 C36,6 44,14 44,25 V53 L38,47 L32,53 L26,47 L20,53 L14,47 Z");
        dc.DrawEllipse(Chip, null, new(20, 25), 3, 4);
        dc.DrawEllipse(Chip, null, new(32, 25), 3, 4);
    }

    private static void Clock(Picture p, DrawingContext dc, Pen ink)
    {
        dc.DrawEllipse(p.Paint("Draw.MetalSide"), ink, new(33, 28), 23, 23);
        dc.DrawEllipse(p.Paint("Draw.MetalTop"), ink, new(28, 32), 23, 23);
        var hand = new Pen(Chip, ink.Thickness * 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        Shape(dc, null, hand, "M28,18 V32 L37,38");
    }

    private static void Disk(Picture p, DrawingContext dc, Pen ink)
    {
        p.Case(dc, new(6, 16, 44, 38), new(12, -8), ink);
        dc.DrawEllipse(p.Paint("Draw.MetalSide"), ink, new(27, 34), 14, 14);
        dc.DrawEllipse(p.Paint("Draw.MetalTop"), ink, new(27, 34), 4, 4);
        Shape(dc, null, new Pen(Chip, ink.Thickness * 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, "M45,49 L33,38");
    }

    private static void Driver(Picture p, DrawingContext dc, Pen ink)
    {
        p.Board(dc, new(5, 42, 40, 10), new(10, -10), ink);
        Shape(dc, Paper, ink, "M23,5 H35 V20 H43 L29,35 L15,20 H23 Z");
    }

    private static void Power(Picture p, DrawingContext dc, Pen ink) =>
        Shape(dc, Paper, ink, "M35,5 L13,34 H27 L22,55 L47,24 H32 Z");

    private static void Folder(Picture p, DrawingContext dc, Pen ink)
    {
        Shape(dc, p.Paint("Draw.PlateSide"), ink, "M6,50 V12 H26 L31,18 H60 V50 Z");
        Shape(dc, p.Paint("Draw.PlateTop"), ink, "M6,50 L14,25 H68 L60,50 Z");
    }

    private static Brush Hex(int rgb) => BitMascot.Frozen(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
}
