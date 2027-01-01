using Avalonia;
using Avalonia.Controls;

namespace BloxCode.Linux.UI;

/// <summary>Side by side with a gap between them, on to a next line when there is no more room: choices, and rows of buttons.</summary>
public sealed class Flow : Panel
{
    static Flow()
    {
        AffectsMeasure<Flow>(GapProperty);
    }

    public static readonly StyledProperty<double> GapProperty = AvaloniaProperty.Register<Flow, double>(nameof(Gap), 6.0);

    public double Gap { get => GetValue(GapProperty); set => SetValue(GapProperty, value); }

    private double _room, _asked;

    protected override Size MeasureOverride(Size available)
    {
        foreach (Control child in Children)
            child.Measure(new Size(available.Width, double.PositiveInfinity));
        _room = available.Width;
        var size = Place(_room, arrange: false);
        _asked = size.Width;
        return size;
    }

    protected override Size ArrangeOverride(Size size)
    {
        // Rounded to whole pixels it gets a hair less than it asked for: still the same lines, or the last one would have no place.
        Place(size.Width > _asked - 1 ? _room : size.Width, arrange: true);
        return size;
    }

    private Size Place(double width, bool arrange)
    {
        double x = 0, y = 0, line = 0, widest = 0;
        int first = 0;
        for (int i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            if (!child.IsVisible)
                continue;
            var want = child.DesiredSize;
            if (x > 0 && x + want.Width > width + 0.01)
            {
                Finish(first, i);
                (x, y, line, first) = (0, y + line + Gap, 0, i);
            }
            line = Math.Max(line, want.Height);
            widest = Math.Max(widest, x + want.Width);
            x += want.Width + Gap;
        }
        Finish(first, Children.Count);
        return new Size(widest, y + line);

        // The whole line is known now: everything in it gets its height.
        void Finish(int from, int to)
        {
            if (!arrange)
                return;
            double at = 0;
            for (int i = from; i < to; i++)
            {
                var child = Children[i];
                if (!child.IsVisible)
                    continue;
                child.Arrange(new Rect(at, y, child.DesiredSize.Width, line));
                at += child.DesiredSize.Width + Gap;
            }
        }
    }
}
