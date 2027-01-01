using System.Windows;
using System.Windows.Controls;

namespace BloxCode.UI;

/// <summary>Side by side with a gap between them, on to a next line when there is no more room: choices, and rows of buttons.</summary>
public sealed class Flow : Panel
{
    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(
        nameof(Gap), typeof(double), typeof(Flow), new FrameworkPropertyMetadata(6.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }

    private double _room, _asked;

    protected override Size MeasureOverride(Size available)
    {
        foreach (UIElement child in InternalChildren)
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
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            if (child.Visibility == Visibility.Collapsed)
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
        Finish(first, InternalChildren.Count);
        return new Size(widest, y + line);

        // The whole line is known now: everything in it gets its height.
        void Finish(int from, int to)
        {
            if (!arrange)
                return;
            double at = 0;
            for (int i = from; i < to; i++)
            {
                var child = InternalChildren[i];
                if (child.Visibility == Visibility.Collapsed)
                    continue;
                child.Arrange(new Rect(at, y, child.DesiredSize.Width, line));
                at += child.DesiredSize.Width + Gap;
            }
        }
    }
}
