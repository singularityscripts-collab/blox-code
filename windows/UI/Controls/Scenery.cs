using System.Windows;
using System.Windows.Media;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>
/// The things the level is made of, drawn as plain rectangles on whole numbers: hills, clouds, the
/// ipê, grass and soil. Whatever looks random comes from a fixed seed, so it never changes by itself.
/// </summary>
internal sealed class Scenery
{
    private readonly DrawingContext _dc;
    private readonly Func<string, Brush> _paint;

    public Scenery(DrawingContext dc, Func<string, Brush> paint) => (_dc, _paint) = (dc, paint);

    public void Fill(double x, double y, double w, double h, string brush)
    {
        if (w > 0 && h > 0)
            _dc.DrawRectangle(_paint(brush), null, new Rect(x, y, w, h));
    }

    public void Fill(double x, double y, double w, double h, Brush brush)
    {
        if (w > 0 && h > 0)
            _dc.DrawRectangle(brush, null, new Rect(x, y, w, h));
    }

    /// <summary>One of the palette's colours, to mix others from.</summary>
    public Color Colour(string brush) => (_paint(brush) as SolidColorBrush)?.Color ?? Colors.Magenta;

    /// <summary>The next of a repeatable row of numbers, from 0 to <paramref name="below"/> - 1.</summary>
    internal static int Next(ref uint seed, int below)
    {
        seed = seed * 1664525 + 1013904223;
        return (int)((seed >> 16) % (uint)below);
    }

    /// <summary>A round thing made of squares <paramref name="u"/> wide.</summary>
    public void Blob(double cx, double cy, double rx, double ry, double u, string brush) => Blob(cx, cy, rx, ry, u, _paint(brush));

    public void Blob(double cx, double cy, double rx, double ry, double u, Brush brush)
    {
        for (double y = -ry; y < ry; y += u)
        {
            double m = (y + u / 2) / ry, w = Math.Floor(rx * Math.Sqrt(1 - m * m) / u + .5) * u;
            Fill(cx - w, cy + y, 2 * w, u, brush);
        }
    }

    public void Cloud(double x, double y)
    {
        Fill(x + 16, y, 40, 8, "Scene.Cloud");
        Fill(x + 8, y + 8, 72, 8, "Scene.Cloud");
        Fill(x, y + 16, 104, 8, "Scene.Cloud");
    }

    /// <summary>Stars only come out in the dark theme.</summary>
    public void Stars(double width, double top, double bottom, double left = 0)
    {
        if (!ThemeManager.IsDark || bottom - top < 8)
            return;
        uint seed = 11;
        var star = BitMascot.Frozen(Color.FromRgb(0xFF, 0xEE, 0xDD));
        const int count = 14;
        for (int i = 0; i < count; i++)
        {
            double x = left + (i + Next(ref seed, 90) / 100.0) * (width - left) / count, y = top + Next(ref seed, (int)(bottom - top));
            _dc.DrawRectangle(star, null, new Rect(Math.Floor(x / 4) * 4, Math.Floor(y / 4) * 4, 4, 4));
        }
    }

    public void Hills(double width, double ground, double amp, double phase, double period, string brush)
    {
        double from = 0, last = double.NaN;
        for (double x = 0; ; x += 8)
        {
            double y = ground - Math.Floor(amp * (.55 + .45 * Math.Sin(x / period + phase) + .18 * Math.Sin(x / period * 2.7 + phase * 2)) / 8 + .5) * 8;
            if (y == last && x < width)
                continue;
            if (!double.IsNaN(last))
                Fill(from, last, Math.Min(x, width) - from, ground - last, brush);
            (from, last) = (x, y);
            if (x >= width)
                return;
        }
    }

    /// <summary>The yellow ipê. <paramref name="s"/> is its scale, <paramref name="up"/> what its trunk is taller by.</summary>
    public void Ipe(double x, double ground, double s, double up = 0)
    {
        double g = ground - up;
        Fill(x - 8 * s, g - 120 * s, 16 * s, 120 * s + up, "Scene.Trunk");
        Fill(x + 4 * s, g - 120 * s, 4 * s, 120 * s + up, "Scene.TrunkShade");
        Fill(x - 12 * s, ground - 8 * s, 24 * s, 8 * s, "Scene.Trunk");
        Fill(x - 32 * s, g - 104 * s, 24 * s, 8 * s, "Scene.Trunk");
        Fill(x + 8 * s, g - 88 * s, 24 * s, 8 * s, "Scene.Trunk");
        foreach (var (bx, by, rx, ry, brush) in Crown)
            Blob(x + bx * s, g + by * s, rx * s, ry * s, s < 1 ? 4 : 8, brush);
        foreach (double petal in new[] { -72.0, -40, 24, 52, 88 })
            if (x + petal >= 0)
                Fill(x + petal, ground - 4, 8, 4, "Scene.Petal");
    }

    private static readonly (double, double, double, double, string)[] Crown =
    {
        (0, -160, 96, 40, "Scene.PetalShade"), (-56, -136, 56, 32, "Scene.PetalShade"), (60, -128, 56, 32, "Scene.PetalShade"),
        (-8, -176, 80, 40, "Scene.Petal"), (-60, -148, 48, 24, "Scene.Petal"), (56, -144, 48, 24, "Scene.Petal"),
        (-24, -192, 40, 16, "Scene.PetalLight"), (40, -160, 24, 8, "Scene.PetalLight"), (-72, -156, 16, 8, "Scene.PetalLight"),
    };

    /// <summary>A strip of grass with tufts hanging from it.</summary>
    public void Grass(double x, double y, double width, uint seed = 7)
    {
        Fill(x, y, width, 8, "Scene.Grass1");
        Tufts(x, y + 8, width, seed);
    }

    public void Tufts(double x, double y, double width, uint seed = 7, int lengths = 3)
    {
        for (double i = 0; i < width;)
        {
            double w = Math.Min(8 * (1 + Next(ref seed, 3)), width - i);
            Fill(x + i, y, w, 4 * Next(ref seed, lengths), "Scene.Grass2");
            i += w;
        }
    }

    public void Flower(double x, double ground, bool pink)
    {
        double tall = pink ? 16 : 12;
        Fill(x + 4, ground - tall, 4, tall, "Scene.Grass2");
        Fill(x, ground - tall - 8, 12, 8, pink ? "Scene.Flower1" : "Scene.Flower2");
    }

    /// <summary>A piece of ground in the air, <paramref name="tall"/> high without the two steps under it.</summary>
    public void Isle(double x, double y, double width, double tall, uint seed)
    {
        if (ThemeManager.IsNewYear)
        {
            Shore.Isle(this, x, y, width, tall);
            return;
        }
        double inset = width >= 150 ? 12 : 8;
        Fill(x, y, width, tall, "Scene.Soil");
        Fill(x, y + tall - 4, width, 4, "Scene.SoilShade");
        Fill(x + inset, y + tall, width - 2 * inset, 8, "Scene.Soil");
        if (tall > 32)
            Fill(x + 2 * inset + 4, y + tall + 8, width - 4 * inset - 8, 8, "Scene.SoilShade");
        Fill(x, y, width, 8, "Scene.Grass1");
        Tufts(x, y + 8, width, seed, tall < 40 ? 2 : 3);   // Short ones where the name is right under them.
    }

    /// <summary>Little stones in the soil.</summary>
    public void Specks(double x, double y, double width, double height, int count, uint seed, Brush brush)
    {
        if (width < 16 || height < 8)
            return;
        for (int i = 0; i < count; i++)
        {
            double sx = x + 4 * Next(ref seed, (int)(width - 12) / 4), sy = y + 4 * Next(ref seed, (int)(height / 4));
            _dc.DrawRectangle(brush, null, new Rect(sx, sy, 8 + 4 * Next(ref seed, 2), 4));
        }
    }

    /// <summary>The uneven line where one layer of soil starts: steps of 0 to 12 above <paramref name="y"/>.</summary>
    public void Jagged(double y, double width, uint seed, Brush brush)
    {
        for (double x = 0; x < width;)
        {
            double w = Math.Min(8 * (2 + Next(ref seed, 6)), width - x), h = 4 * Next(ref seed, 4);
            if (h > 0)
                _dc.DrawRectangle(brush, null, new Rect(x, y - h, w, h));
            x += w;
        }
    }
}

public enum SceneKind
{
    /// <summary>Home: sky, hills and the ipê, down to the grass at <see cref="SceneView.Ground"/>, and stones under it.</summary>
    Home,
    /// <summary>The strip over a page.</summary>
    Band,
    /// <summary>The window while Roblox opens; its grass grows behind Bit.</summary>
    Opening,
    /// <summary>Only the tufts that hang from the grass, over a page that scrolls.</summary>
    Tufts,
    /// <summary>The strip of grass itself, over those tufts.</summary>
    Turf,
}

/// <summary>The level's scenery behind something. Drawn once for each size and theme, never by a timer.</summary>
public sealed class SceneView : ThemedElement
{
    private const FrameworkPropertyMetadataOptions Render = FrameworkPropertyMetadataOptions.AffectsRender;

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(SceneKind), typeof(SceneView), new FrameworkPropertyMetadata(SceneKind.Home, Render));
    public static readonly DependencyProperty GroundProperty = DependencyProperty.Register(
        nameof(Ground), typeof(double), typeof(SceneView), new FrameworkPropertyMetadata(0.0, Render));
    public static readonly DependencyProperty SunProperty = DependencyProperty.Register(
        nameof(Sun), typeof(double), typeof(SceneView), new FrameworkPropertyMetadata(704.0, Render));
    public static readonly DependencyProperty FreeProperty = DependencyProperty.Register(
        nameof(Free), typeof(double), typeof(SceneView), new FrameworkPropertyMetadata(double.NaN, Render));
    public static readonly DependencyProperty WordsProperty = DependencyProperty.Register(
        nameof(Words), typeof(double), typeof(SceneView), new FrameworkPropertyMetadata(0.0, Render));
    public static readonly DependencyProperty FreeEndProperty = DependencyProperty.Register(
        nameof(FreeEnd), typeof(double), typeof(SceneView), new FrameworkPropertyMetadata(0.0, Render));
    public static readonly DependencyProperty GrownProperty = DependencyProperty.Register(
        nameof(Grown), typeof(double), typeof(SceneView), new FrameworkPropertyMetadata(double.PositiveInfinity, Render));

    public SceneView()
    {
        IsHitTestVisible = false;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
    }

    public SceneKind Kind { get => (SceneKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    /// <summary>Where the grass is, from the top of the scene.</summary>
    public double Ground { get => (double)GetValue(GroundProperty); set => SetValue(GroundProperty, value); }
    /// <summary>Middle of the sun, across.</summary>
    public double Sun { get => (double)GetValue(SunProperty); set => SetValue(SunProperty, value); }
    /// <summary>How far, from the left, the band has words: no star or cloud goes behind them.</summary>
    public double Words { get => (double)GetValue(WordsProperty); set => SetValue(WordsProperty, value); }
    /// <summary>From where to where, down, the soil has nothing over it and may show stones. NaN for no stones at all.</summary>
    public double Free { get => (double)GetValue(FreeProperty); set => SetValue(FreeProperty, value); }
    public double FreeEnd { get => (double)GetValue(FreeEndProperty); set => SetValue(FreeEndProperty, value); }
    /// <summary>How far, from the left, there is grass already.</summary>
    public double Grown { get => (double)GetValue(GrownProperty); set => SetValue(GrownProperty, value); }

    /// <summary>Stones where nothing is written: the page's outer edges, and all across from <see cref="Free"/> on.</summary>
    private void Stones(Scenery s, double w, double h, double edge, double across)
    {
        if (double.IsNaN(Free))
            return;
        var stone = Paint("Scene.Speck");
        s.Specks(4, Ground + 24, edge - 4, h - Ground - 32, 3, 5, stone);
        s.Specks(w - edge, Ground + 24, edge - 4, h - Ground - 32, 3, 8, stone);
        s.Specks(edge, Free, w - 2 * edge, FreeEnd - Free, (int)across, 9, stone);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = Math.Ceiling(ActualWidth), h = Math.Ceiling(ActualHeight), g = Ground;
        if (w <= 0 || h <= 0)
            return;
        var s = new Scenery(dc, Paint);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        if (ThemeManager.IsNewYear)
        {
            NewYear(s, w, h, g);
            dc.Pop();
            return;
        }
        switch (Kind)
        {
            case SceneKind.Home:
                double sky = Math.Max(0, g - 192);
                s.Fill(0, 0, w, sky, "Scene.Sky1");
                s.Fill(0, sky, w, g - sky, "Scene.Sky2");
                s.Stars(w, 40, sky - 8);
                s.Blob(Sun, Math.Min(68, g / 4), 40, 40, 8, "Scene.Sun");
                foreach (var (x, y) in new[] { (292, 132), (872, 16), (1180, 96) })
                    if (y + 32 < g - 120)
                        s.Cloud(x, y);
                if (Sun > 600 && g > 340)
                    s.Cloud(420, 40);
                s.Hills(w, g, Math.Min(136, g * .34), 1.2, 120, "Scene.Hill1");
                s.Hills(w, g, Math.Min(64, g * .16), 3.4, 90, "Scene.Hill2");
                s.Ipe(72, g, 1, g > 340 ? 64 : 24);
                for (double x = 516; x < w - 40; x += 212)
                    s.Flower(x, g, x % 424 != 304);
                s.Fill(0, g, w, h - g, "Scene.Soil");
                s.Grass(0, g, w);
                Stones(s, w, h, 32, w / 60);
                break;

            case SceneKind.Band:
                s.Fill(0, 0, w, h - 48, "Scene.Sky1");
                s.Fill(0, h - 48, w, 48, "Scene.Sky2");
                s.Stars(w, 48, h - 48, Math.Max(w * .55, Words + 8));
                if (w > 980 && Words < w - 388)
                    s.Cloud(w - 380, h - 84);
                s.Hills(w, h, 40, 2, 110, "Scene.Hill1");
                s.Hills(w, h, 16, 3.4, 80, "Scene.Hill2");
                if (h >= 140)   // Lower than that its crown would be behind the window's buttons.
                    s.Ipe(w - 68, h, .5);
                break;

            case SceneKind.Opening:
                s.Fill(0, 0, w, 104, "Scene.Sky1");
                s.Fill(0, 104, w, g - 104, "Scene.Sky2");
                s.Stars(w, 44, 100);
                s.Cloud(300, 44);
                s.Cloud(60, 60);
                s.Hills(w, g, 72, .4, 70, "Scene.Hill1");
                s.Hills(w, g, 32, 3, 50, "Scene.Hill2");
                double grown = Math.Min(w, Grown);
                for (double x = 20, i = 0; x + 12 < Math.Min(grown, 480); x += 56, i++)
                    s.Flower(x, g, i % 2 == 0);
                s.Fill(488, g - 92, 8, 92, "Brush.Ink");
                s.Fill(484, g - 8, 16, 8, "Brush.Ink");
                foreach (var (up, wide) in new[] { (88, 40), (80, 32), (72, 24), (64, 32), (56, 40) })
                    s.Fill(496, g - up, wide, 8, "Scene.Petal");
                s.Fill(0, g, w, h - g, "Scene.Soil");
                s.Fill(0, g, w, 8, "Scene.SoilTop");
                s.Grass(0, g, grown);
                Stones(s, w, h, 16, 5);
                break;

            case SceneKind.Tufts:
                s.Tufts(0, 0, w);
                break;

            case SceneKind.Turf:
                s.Fill(0, 0, w, h, "Scene.Grass1");
                break;
        }
        dc.Pop();
    }

    /// <summary>The same places by the sea (see <see cref="Shore"/>).</summary>
    private void NewYear(Scenery s, double w, double h, double g)
    {
        switch (Kind)
        {
            case SceneKind.Home:
                Shore.Home(s, w, h, g, Sun);
                break;
            case SceneKind.Band:
                Shore.Band(s, w, h, Words);
                break;
            case SceneKind.Opening:
                Shore.Opening(s, w, h, g, Grown);
                break;
            case SceneKind.Turf:
                Shore.Promenade(s, 0, 0, w);
                break;
            case SceneKind.Tufts:   // The lower half of the same strip.
                Shore.Promenade(s, 0, -8, w);
                break;
        }
        if (double.IsNaN(Free))
            return;
        var bubble = Paint("Scene.Speck");
        double edge = Kind == SceneKind.Home ? 32 : 16;
        if (Kind is not (SceneKind.Home or SceneKind.Opening))
            return;
        Shore.Bubbles(s, 4, g + 32, edge - 4, h - g - 40, 2, 5, bubble);
        Shore.Bubbles(s, w - edge, g + 32, edge - 4, h - g - 40, 2, 8, bubble);
        Shore.Bubbles(s, edge, Free, w - 2 * edge, FreeEnd - Free, (int)(w / 120), 9, bubble);
    }
}

/// <summary>A layer of soil: its uneven top, which goes over the layer above, and stones along the page's edges.</summary>
public sealed class SoilLayer : ThemedElement
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(SoilLayer), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty IndexProperty = DependencyProperty.Register(
        nameof(Index), typeof(int), typeof(SoilLayer), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public SoilLayer()
    {
        IsHitTestVisible = false;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
    }

    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    /// <summary>The first one, right under the grass, has a straight top.</summary>
    public int Index { get => (int)GetValue(IndexProperty); set => SetValue(IndexProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = Math.Ceiling(ActualWidth), h = Math.Ceiling(ActualHeight);
        if (Fill is not SolidColorBrush fill || w <= 0 || h <= 0)
            return;
        dc.DrawRectangle(fill, null, new Rect(0, 0, w, h));
        var s = new Scenery(dc, Paint);
        uint seed = (uint)(31 + Index * 17);
        if (ThemeManager.IsNewYear)
        {
            var light = BitMascot.Frozen(BitMascot.Mix(fill.Color, Colors.White, .12));
            if (Index > 0)
                Shore.Swell(s, w, Index, fill, BitMascot.Frozen(BitMascot.Mix(fill.Color, Colors.White, .3)));
            int some = (int)Math.Clamp(h / 110, 1, 3);
            Shore.Bubbles(s, 4, 24, 28, h - 32, some, seed, light);
            Shore.Bubbles(s, w - 40, 24, 28, h - 32, some, seed + 3, light);
            return;
        }
        if (Index > 0)
            s.Jagged(0, w, seed, fill);
        var stone = BitMascot.Frozen(BitMascot.Mix(fill.Color, Colors.Black, .16));
        int each = (int)Math.Clamp(h / 60, 1, 5);
        s.Specks(4, 16, 28, h - 24, each, seed, stone);
        s.Specks(w - 40, 16, 28, h - 24, each, seed + 3, stone);
    }
}
