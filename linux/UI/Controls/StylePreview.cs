using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>A style seen from afar, for choosing it: its page, menu and Bit in flat shapes, in its own light colours whatever is on screen now; New Year's Eve, at night.</summary>
public sealed class StylePreview : Control
{
    private const double W = 152, H = 86;

    private readonly AppStyle _style;
    private readonly IResourceProvider _palette;

    public StylePreview(AppStyle style)
    {
        _style = style;
        _palette = ThemeManager.Palette(style);
    }

    protected override Size MeasureOverride(Size available) => new(W, H);

    public override void Render(DrawingContext dc)
    {
        if (_style == AppStyle.Manual)
            Manual(dc);
        else
            Level(dc);
    }

    private void Manual(DrawingContext dc)
    {
        Fill(dc, "Brush.Frame", 0, 0, W, H);
        Fill(dc, "Brush.Bg", 8, 10, 108, 66);
        // The tabs, the second one open
        for (int i = 0; i < 4; i++)
            dc.DrawRectangle(Paint(i == 1 ? "Brush.NavSelected" : "Brush.Tab"), null, new Rect(115, 16 + i * 12, i == 1 ? 27 : 24, 10), 2, 2);
        Fill(dc, "Brush.NavSelected", 115, 28, 4, 10);
        // Title, lines, a rule and the page's button
        Fill(dc, "Brush.Text", 15, 17, 34, 6);
        Fill(dc, "Brush.TextMuted", 15, 28, 44, 2);
        Fill(dc, "Brush.TextMuted", 15, 33, 36, 2);
        Fill(dc, "Brush.Text", 15, 42, 46, 1);
        Fill(dc, "Brush.TextMuted", 15, 48, 40, 2);
        dc.DrawRectangle(Paint("Brush.AccentFill"), null, new Rect(15, 57, 46, 12), 2, 2);
        // Bit on his plate
        Shape(dc, "Draw.PlateTop", new(68, 66), new(78, 58), new(112, 58), new(102, 66));
        Shape(dc, "Draw.PlateSide", new(102, 66), new(112, 58), new(112, 62), new(102, 70));
        Fill(dc, "Draw.PlateFront", 68, 66, 34, 4);
        Bit(dc, 73, 27, 2);
    }

    private void Level(DrawingContext dc)
    {
        Fill(dc, "Scene.Sky1", 0, 0, W, H);
        Fill(dc, "Scene.Sky2", 0, 22, W, 20);
        // The menu, with a page open
        for (int i = 0; i < 4; i++)
            Fill(dc, i == 1 ? "Brush.NavSelected" : "Scene.Hill1", 8 + i * 22, 6, 18, 8);
        Fill(dc, "Scene.Cloud", 58, 22, 24, 4);
        Fill(dc, "Scene.Cloud", 62, 18, 12, 4);
        Fill(dc, "Scene.Sun", 132, 6, 12, 12);
        if (_style == AppStyle.Virada)
            Fireworks(dc);
        Fill(dc, "Brush.OnFrame", 8, 24, 36, 7);
        for (int i = 0; i < 5; i++)
            Fill(dc, "Scene.Hill2", 96 + i * 4, 38 - 4 * Math.Min(i, 4 - i), 40 - i * 4, 8 + 4 * Math.Min(i, 4 - i));
        Fill(dc, "Scene.Grass1", 0, 42, W, 4);
        Fill(dc, "Scene.Grass2", 0, 46, W, 2);
        Fill(dc, "Brush.Depth1", 0, 48, W, 22);
        // The ground, a layer deeper
        Fill(dc, "Brush.Depth2", 0, 70, W, 16);
        Fill(dc, "Brush.Depth2", 20, 68, 36, 2);
        Fill(dc, "Brush.Depth2", 92, 66, 28, 4);
        Fill(dc, "Brush.AccentFill", 10, 53, 42, 8);
        Fill(dc, "Brush.AccentFill", 8, 55, 46, 4);
        Fill(dc, "Brush.AccentShade", 10, 61, 42, 3);
        Fill(dc, "Brush.TextMuted", 64, 54, 48, 2);
        Fill(dc, "Brush.TextMuted", 64, 59, 36, 2);
        Fill(dc, "Brush.TextMuted", 8, 76, 56, 2);
        if (_style == AppStyle.Virada)
        {
            // The wave of the promenade, and his hat
            for (int i = 0; i < 19; i++)
                Fill(dc, "Scene.Grass2", i * 8, 44 + i % 2 * 2, 8, 2);
            Fill(dc, "Scene.Petal", 108, 12, 10, 2);
            Fill(dc, "Scene.Flower1", 110, 10, 6, 2);
            Fill(dc, "Scene.Petal", 112, 6, 2, 4);
        }
        Bit(dc, 104, 8, 2);
    }

    private void Fireworks(DrawingContext dc)
    {
        foreach (var (x, y, key) in new[] { (60, 18, "Scene.Petal"), (88, 26, "Scene.Flower1") })
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.Tau / 8;
                Fill(dc, key, x + Math.Round(Math.Cos(a) * 5) * 2, y + Math.Round(Math.Sin(a) * 5) * 2 - 4, 2, 2);
                Fill(dc, "Brush.OnFrame", x + Math.Round(Math.Cos(a) * 2) * 2, y + Math.Round(Math.Sin(a) * 2) * 2 - 4, 2, 2);
            }
    }

    private void Bit(DrawingContext dc, double x, double y, double unit)
    {
        foreach (var (bx, by, bw, bh, part) in BitMascot.Pose(MascotMood.Idle, 0, false))
        {
            IBrush brush = part switch
            {
                BitPart.Screen => Paint("Brush.MascotEye"),
                BitPart.Glow => BitMascot.Glow,
                BitPart.Spark => BitMascot.Spark,
                BitPart.SparkDim => BitMascot.SparkDim,
                BitPart.Top => BitMascot.Frozen(BitMascot.Mix(Colour("Brush.Mascot"), Colors.White, .28)),
                BitPart.Shade => BitMascot.Frozen(BitMascot.Mix(Colour("Brush.Mascot"), Colors.Black, .2)),
                _ => Paint("Brush.Mascot"),
            };
            dc.DrawRectangle(brush, null, new Rect(x + bx * unit, y + by * unit, bw * unit, bh * unit));
        }
    }

    private IBrush Paint(string key) => _palette.TryGetResource(key, _style == AppStyle.Virada ? ThemeVariant.Dark : ThemeVariant.Light, out object? found) && found is IBrush brush ? brush : Brushes.Magenta;
    private Color Colour(string key) => ((ISolidColorBrush)Paint(key)).Color;
    private void Fill(DrawingContext dc, string key, double x, double y, double w, double h) => dc.DrawRectangle(Paint(key), null, new Rect(x, y, w, h));

    private void Shape(DrawingContext dc, string key, Point from, params Point[] points)
    {
        var shape = new StreamGeometry();
        using (var pen = shape.Open())
        {
            pen.BeginFigure(from, isFilled: true);
            foreach (var point in points)
                pen.LineTo(point);
            pen.EndFigure(true);
        }
        dc.DrawGeometry(Paint(key), null, shape);
    }
}
