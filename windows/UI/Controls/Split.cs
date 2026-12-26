using System.Windows;
using System.Windows.Controls;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>Two blocks side by side, the second one with a fixed width; one over the other when there is no room for both.</summary>
public sealed class Split : Panel
{
    private const double OneColumn = 600;

    /// <summary>Width of the second block.</summary>
    public double Side { get; set; } = 272;

    private static double Gap => ThemeManager.Style == AppStyle.Manual ? 32 : 36;
    private bool _stacked;

    protected override Size MeasureOverride(Size available)
    {
        UIElement main = InternalChildren[0], side = InternalChildren[1];
        _stacked = available.Width < OneColumn;
        main.Measure(new Size(_stacked ? available.Width : Math.Max(0, available.Width - Side - Gap), double.PositiveInfinity));
        side.Measure(new Size(_stacked ? available.Width : Side, double.PositiveInfinity));
        double a = main.DesiredSize.Height, b = side.DesiredSize.Height;
        return new Size(double.IsInfinity(available.Width) ? main.DesiredSize.Width + Gap + Side : available.Width, _stacked ? a + 20 + b : Math.Max(a, b));
    }

    protected override Size ArrangeOverride(Size size)
    {
        UIElement main = InternalChildren[0], side = InternalChildren[1];
        if (_stacked)
        {
            main.Arrange(new Rect(0, 0, size.Width, main.DesiredSize.Height));
            side.Arrange(new Rect(0, main.DesiredSize.Height + 20, size.Width, side.DesiredSize.Height));
        }
        else
        {
            main.Arrange(new Rect(0, 0, Math.Max(0, size.Width - Side - Gap), size.Height));
            side.Arrange(new Rect(Math.Max(0, size.Width - Side), 0, Side, size.Height));
        }
        return size;
    }
}

/// <summary>Choices in one line at their own width when they all fit; otherwise in equal cells, two to a line.</summary>
public sealed class ChoiceGrid : Panel
{
    private const double Gap = 6;
    private bool _oneLine;
    private double _cell, _height;

    protected override Size MeasureOverride(Size available)
    {
        foreach (UIElement child in InternalChildren)
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        int count = InternalChildren.Count;
        if (count == 0)
            return new Size();
        double all = InternalChildren.Cast<UIElement>().Sum(c => c.DesiredSize.Width) + Gap * (count - 1);
        _height = InternalChildren.Cast<UIElement>().Max(c => c.DesiredSize.Height);
        _oneLine = all <= available.Width;
        if (_oneLine)
            return new Size(all, _height);
        _cell = Math.Max(0, (available.Width - Gap) / 2);
        int lines = (count + 1) / 2;
        return new Size(available.Width, lines * _height + (lines - 1) * Gap);
    }

    protected override Size ArrangeOverride(Size size)
    {
        double x = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            if (_oneLine)
            {
                child.Arrange(new Rect(x, 0, child.DesiredSize.Width, _height));
                x += child.DesiredSize.Width + Gap;
            }
            else
                child.Arrange(new Rect(i % 2 * (_cell + Gap), i / 2 * (_height + Gap), _cell, _height));
        }
        return size;
    }
}
