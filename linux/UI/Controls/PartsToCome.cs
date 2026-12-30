using Avalonia;
using Avalonia.Media;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>
/// Where the rows of a list will be, while they are asked for: the manual's dashed outlines, or blocks of earth. They are
/// put there one after another and then stay still; a loading mark that goes round forever would only tire the PC.
/// </summary>
public sealed class PartsToCome : ThemedElement
{
    private const int Rows = 3;
    private const double Tall = 56;
    private int _rows = Rows;

    public PartsToCome() => IsHitTestVisible = false;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsVisibleProperty || !IsVisible)
            return;
        Motion.Run(this, 0, 200, t =>
        {
            _rows = Math.Min(Rows, 1 + (int)(t * Rows));
            InvalidateVisual();
        });
    }

    protected override Size MeasureOverride(Size available) => new(0, Rows * Tall);

    public override void Render(DrawingContext dc)
    {
        bool level = ThemeManager.Style == AppStyle.Fase;
        var fill = Paint(level ? "Brush.SurfaceAlt" : "Draw.Ghost");
        var line = level ? null : new Pen(Paint("Brush.BorderStrong"), 1.5, new DashStyle(new double[] { 4, 3 }, 0));
        for (int i = 0; i < _rows; i++)
            foreach (var part in new[] { new Rect(0.75, i * Tall + 10.75, 168.5, 34.5), new Rect(Bounds.Width - 64.75, i * Tall + 10.75, 64, 34.5) })
                if (level)
                    dc.DrawGeometry(fill, null, StyleBox.Notched(Math.Floor(part.X), Math.Floor(part.Y), Math.Ceiling(part.Right), Math.Ceiling(part.Bottom), 4, 4));
                else
                    dc.DrawRectangle(fill, line, part, 4, 4);
    }
}
