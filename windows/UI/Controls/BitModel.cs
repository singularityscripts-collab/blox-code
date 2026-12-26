using System.Windows;
using System.Windows.Media;

namespace BloxCode.UI;

public enum BitPlate
{
    /// <summary>6 x 2 studs, Bit alone: the opening window, the launch menu.</summary>
    Small,
    /// <summary>9 x 3 studs, with room for a block beside Bit: Home.</summary>
    Wide,
}

/// <summary>
/// Bit as a solid model on a studded plate, the way an assembly manual draws it. The shape is
/// <see cref="BitMascot.Pose"/> given depth, so there is one Bit. <see cref="Rows"/> leaves him
/// built only up to a height, with a dashed outline of what is missing.
/// Drawn once per change (no timers): a dozen or two flat polygons and lines.
/// </summary>
public sealed class BitModel : ThemedElement
{
    private const FrameworkPropertyMetadataOptions Render = FrameworkPropertyMetadataOptions.AffectsRender;

    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(
        nameof(Unit), typeof(double), typeof(BitModel), new FrameworkPropertyMetadata(8.5, Render | FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty PlateProperty = DependencyProperty.Register(
        nameof(Plate), typeof(BitPlate), typeof(BitModel), new FrameworkPropertyMetadata(BitPlate.Small, Render | FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty MoodProperty = DependencyProperty.Register(
        nameof(Mood), typeof(MascotMood), typeof(BitModel), new FrameworkPropertyMetadata(MascotMood.Idle, Render));
    public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(
        nameof(Rows), typeof(int), typeof(BitModel), new FrameworkPropertyMetadata(BitMascot.Rows, Render, null, (_, v) => Math.Clamp((int)v, 0, BitMascot.Rows)));
    public static readonly DependencyProperty BlockFaceProperty = DependencyProperty.Register(
        nameof(BlockFace), typeof(Brush), typeof(BitModel), new FrameworkPropertyMetadata(null, Render));
    public static readonly DependencyProperty BlockColorProperty = DependencyProperty.Register(
        nameof(BlockColor), typeof(Color), typeof(BitModel), new FrameworkPropertyMetadata(Color.FromRgb(0xF7, 0xB9, 0xC3), Render));

    /// <summary>Size of one of Bit's cells. The whole drawing scales with it; its lines don't.</summary>
    public double Unit { get => (double)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public BitPlate Plate { get => (BitPlate)GetValue(PlateProperty); set => SetValue(PlateProperty, value); }
    public MascotMood Mood { get => (MascotMood)GetValue(MoodProperty); set => SetValue(MoodProperty, value); }
    /// <summary>How many of the 17 rows are built, from the feet up.</summary>
    public int Rows { get => (int)GetValue(RowsProperty); set => SetValue(RowsProperty, value); }
    /// <summary>What the block beside Bit shows (a game's picture); null leaves the block out. Wide plate only.</summary>
    public Brush? BlockFace { get => (Brush?)GetValue(BlockFaceProperty); set => SetValue(BlockFaceProperty, value); }
    /// <summary>The block's sides are shades of this.</summary>
    public Color BlockColor { get => (Color)GetValue(BlockColorProperty); set => SetValue(BlockColorProperty, value); }

    /// <summary>Built up to a part of the way (0 to 1): a download's progress.</summary>
    public void Build(double fraction) => Rows = (int)Math.Round(BitMascot.Rows * Math.Clamp(fraction, 0, 1));

    // The drawings' own coordinates: Bit's corner, how far he goes back, the plate and its studs, at the cell size they were drawn with.
    private sealed record Layout(double Unit, Size Size, Point Bit, Vector Depth, Rect Plate, Vector PlateDepth, int StudsAcross, int StudsDeep);

    private static readonly Layout Small = new(8.5, new(212, 214), new(20, 39), new(16, -12), new(4, 196, 164, 14), new(40, -28), 6, 2);
    private static readonly Layout Wide = new(10, new(344, 256), new(22, 48), new(24, -18), new(4, 236, 268, 18), new(70, -52), 9, 3);
    private static readonly Rect Block = new(196, 136, 82, 82);
    private static readonly Vector BlockDepth = new(30, -22);

    private Layout Drawing => Plate == BitPlate.Small ? Small : Wide;

    protected override Size MeasureOverride(Size available)
    {
        double k = Unit / Drawing.Unit;
        return new Size(Drawing.Size.Width * k, Drawing.Size.Height * k);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var l = Drawing;
        double k = Unit / l.Unit;
        var ink = Line("Brush.Ink", 1.5);

        // The plate, then its studs from the back row to the front.
        Rect plate = new(l.Plate.X * k, l.Plate.Y * k, l.Plate.Width * k, l.Plate.Height * k);
        Box(dc, plate, l.PlateDepth * k, Paint("Draw.PlateFront"), Paint("Draw.PlateTop"), Paint("Draw.PlateSide"), ink);
        var thin = Line("Brush.Ink", 1);
        double step = plate.Width / l.StudsAcross, rx = step * .29, ry = step * .145;
        for (int row = l.StudsDeep - 1; row >= 0; row--)
            for (int i = 0; i < l.StudsAcross; i++)
            {
                double back = (row + .5) / l.StudsDeep;
                double x = plate.X + step * (i + .5) + l.PlateDepth.X * k * back, y = plate.Y + l.PlateDepth.Y * k * back, top = y - 4 * k;
                dc.DrawGeometry(Paint("Draw.PlateFront"), thin, Path(false, g =>
                {
                    g.BeginFigure(new(x - rx, top), true, false);
                    g.LineTo(new(x - rx, y), true, false);
                    g.ArcTo(new(x + rx, y), new(rx, ry), 0, false, SweepDirection.Counterclockwise, true, false);
                    g.LineTo(new(x + rx, top), true, false);
                }));
                dc.DrawEllipse(Paint("Draw.Stud"), thin, new(x, top), rx, ry);
            }

        if (Plate == BitPlate.Wide && BlockFace is { } face)
        {
            var c = BlockColor;
            Box(dc, new(Block.X * k, Block.Y * k, Block.Width * k, Block.Height * k), BlockDepth * k,
                face, BitMascot.Frozen(BitMascot.Mix(c, Colors.White, .5)), BitMascot.Frozen(BitMascot.Mix(c, Colors.Black, .2)), ink);
        }
        DrawBit(dc, new(l.Bit.X * k, l.Bit.Y * k), Unit, l.Depth * k, ink);
    }

    private void DrawBit(DrawingContext dc, Point at, double u, Vector depth, Pen ink)
    {
        var body = Paint("Brush.Mascot") is SolidColorBrush solid ? solid.Color : Colors.Orange;
        var pose = BitMascot.Pose(Mood, 0, animated: false);
        var parts = new BitPart?[BitMascot.Columns, BitMascot.Rows];
        foreach (var (x, y, w, h, part) in pose)
            for (int i = x; i < x + w; i++)
                for (int j = Math.Max(0, y); j < Math.Min(BitMascot.Rows, y + h); j++)
                    parts[i, j] = part;

        int from = BitMascot.Rows - Rows;   // The first row that is built.
        bool Is(int x, int y) => x is >= 0 and < BitMascot.Columns && y is >= 0 and < BitMascot.Rows && parts[x, y] is not null;
        bool Built(int x, int y) => y >= from && Is(x, y);
        Point P(double x, double y, double back = 0) => new(at.X + x * u + depth.X * back, at.Y + y * u + depth.Y * back);

        if (from > 0)
        {
            bool Missing(int x, int y) => y < from && Is(x, y);
            var dashed = new Pen(Paint("Brush.Ink"), 1.1) { DashStyle = new DashStyle(new[] { 3.6, 3.6 }, 0), DashCap = PenLineCap.Flat };
            dc.DrawGeometry(Paint("Draw.Ghost"), null, Path(true, g => { foreach (var r in Runs(Missing)) Quad(g, P(r.X, r.Y), P(r.X + r.W, r.Y), P(r.X + r.W, r.Y + 1), P(r.X, r.Y + 1)); }));
            dc.DrawGeometry(null, dashed, Outline(Missing, P));
        }

        // The faces that go back: the top of each run and the right of each column, the far ones first.
        Brush lit = BitMascot.Frozen(BitMascot.Mix(body, Colors.White, .42)), dark = BitMascot.Frozen(BitMascot.Mix(body, Colors.Black, .34));
        bool dim = Mood == MascotMood.Sad;
        Brush sparkLit = dim ? BitMascot.SparkDim : BitMascot.Frozen(Color.FromRgb(0xFF, 0xE3, 0xA6)), sparkDark = dim ? BitMascot.SparkDim : BitMascot.Frozen(Color.FromRgb(0xD9, 0xA0, 0x33));
        var faces = new List<(double Order, Brush Fill, Geometry Shape)>();
        for (int y = 0; y < BitMascot.Rows; y++)
            for (int x = 0; x < BitMascot.Columns; x++)
            {
                int start = x;
                while (Built(x, y) && !Built(x, y - 1))
                    x++;
                if (x > start)
                    faces.Add((x - y, y < 2 ? sparkLit : lit, Quad(P(start, y), P(x, y), P(x, y, 1), P(start, y, 1))));
            }
        for (int x = 0; x < BitMascot.Columns; x++)
            for (int y = 0; y < BitMascot.Rows; y++)
            {
                int start = y;
                while (Built(x, y) && !Built(x + 1, y) && (y < 2) == (start < 2))
                    y++;
                if (y > start)
                {
                    faces.Add((x - start + .5, start < 2 ? sparkDark : dark, Quad(P(x + 1, start), P(x + 1, y), P(x + 1, y, 1), P(x + 1, start, 1))));
                    y--;   // The antenna's column changes colour right where its spark ends.
                }
            }
        foreach (var (_, fill, shape) in faces.OrderBy(f => f.Order))
            dc.DrawGeometry(fill, ink, shape);

        // The front: flat blocks, side by side, so without the soft edges that would show seams between them.
        var front = new DrawingGroup();
        RenderOptions.SetEdgeMode(front, EdgeMode.Aliased);
        Brush top = BitMascot.Frozen(BitMascot.Mix(body, Colors.White, .28)), shade = BitMascot.Frozen(BitMascot.Mix(body, Colors.Black, .2));
        using (var g = front.Open())
            foreach (var (x, y, w, h, part) in pose)
            {
                int first = Math.Max(y, from);
                if (first < y + h)
                    g.DrawRectangle(part switch
                    {
                        BitPart.Top => top,
                        BitPart.Body => Paint("Brush.Mascot"),
                        BitPart.Shade => shade,
                        BitPart.Screen => Paint("Brush.MascotEye"),
                        BitPart.Glow => BitMascot.Glow,
                        BitPart.Spark => BitMascot.Spark,
                        _ => BitMascot.SparkDim,
                    }, null, new Rect(P(x, first), P(x + w, y + h)));
            }
        dc.DrawDrawing(front);
        dc.DrawGeometry(null, ink, Outline(Built, P));
    }

    /// <summary>A box seen from the front, a little from above and from the right.</summary>
    internal static void Box(DrawingContext dc, Rect r, Vector back, Brush front, Brush top, Brush side, Pen pen)
    {
        dc.DrawGeometry(top, pen, Quad(r.TopLeft, r.TopRight, r.TopRight + back, r.TopLeft + back));
        dc.DrawGeometry(side, pen, Quad(r.TopRight, r.BottomRight, r.BottomRight + back, r.TopRight + back));
        dc.DrawRectangle(front, pen, r);
    }

    private static IEnumerable<(int X, int Y, int W)> Runs(Func<int, int, bool> on)
    {
        for (int y = 0; y < BitMascot.Rows; y++)
            for (int x = 0; x < BitMascot.Columns; x++)
            {
                int start = x;
                while (on(x, y))
                    x++;
                if (x > start)
                    yield return (start, y, x - start);
            }
    }

    /// <summary>The lines between what is on and what isn't, joined into long ones.</summary>
    private static Geometry Outline(Func<int, int, bool> on, Func<double, double, double, Point> at) => Path(false, g =>
    {
        void Segment(double x1, double y1, double x2, double y2)
        {
            g.BeginFigure(at(x1, y1, 0), false, false);
            g.LineTo(at(x2, y2, 0), true, false);
        }
        for (int y = 0; y <= BitMascot.Rows; y++)
            for (int x = 0; x < BitMascot.Columns; x++)
            {
                int start = x;
                while (x < BitMascot.Columns && on(x, y) != on(x, y - 1))
                    x++;
                if (x > start)
                    Segment(start, y, x, y);
            }
        for (int x = 0; x <= BitMascot.Columns; x++)
            for (int y = 0; y < BitMascot.Rows; y++)
            {
                int start = y;
                while (y < BitMascot.Rows && on(x, y) != on(x - 1, y))
                    y++;
                if (y > start)
                    Segment(x, start, x, y);
            }
    });

    private static Geometry Quad(Point a, Point b, Point c, Point d) => Path(false, g => Quad(g, a, b, c, d));

    private static void Quad(StreamGeometryContext g, Point a, Point b, Point c, Point d)
    {
        g.BeginFigure(a, true, true);
        g.PolyLineTo(new[] { b, c, d }, true, true);
    }

    private static Geometry Path(bool nonzero, Action<StreamGeometryContext> draw)
    {
        var shape = new StreamGeometry { FillRule = nonzero ? FillRule.Nonzero : FillRule.EvenOdd };
        using (var g = shape.Open())
            draw(g);
        shape.Freeze();
        return shape;
    }
}
