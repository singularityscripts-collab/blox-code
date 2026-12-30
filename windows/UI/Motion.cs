using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>
/// The interface's entrance animations: a page's top-level blocks rise into place, one a little after
/// another. Nothing fades in: hiding a page to show it again is an empty white sheet for a moment, a flash. Off when the user turned animations off in Appearance, or Windows' own
/// "Animation effects" setting is off.
/// </summary>
public static class Motion
{
    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    public static bool Enabled => Store.Settings.Animations && SystemParameters.ClientAreaAnimation;

    /// <summary>Animates a page that was just put on screen.</summary>
    public static void EnterPage(FrameworkElement page)
    {
        if (!Enabled)
            return;
        if (Blocks(page) is { } blocks)
        {
            int i = 0;
            foreach (var block in blocks.Children.OfType<FrameworkElement>().Take(8))
                Rise(block, distance: 8 + 3 * i++);
        }
        else
            Rise(page, distance: 8);
    }

    /// <summary>The panel holding a page's cards: the first panel inside its scroll viewer.</summary>
    private static Panel? Blocks(FrameworkElement page)
    {
        object? content = page is UserControl { Content: ScrollViewer scroll } ? scroll.Content : (page as UserControl)?.Content;
        for (int depth = 0; depth < 3 && content is not null; depth++)
        {
            if (content is Panel { Children.Count: > 1 } panel and not Grid)
                return panel;
            content = content switch
            {
                Grid grid => grid.Children.OfType<StackPanel>().FirstOrDefault(p => p.Children.Count > 1),
                Decorator decorator => decorator.Child,
                _ => null,
            };
        }
        return content as Panel;
    }

    /// <summary>Slides one element up into its place.</summary>
    private static void Rise(FrameworkElement element, double distance)
    {
        // Only elements without a transform of their own.
        if (element.RenderTransform is not null && element.RenderTransform != Transform.Identity)
            return;
        var shift = new TranslateTransform();
        element.RenderTransform = shift;
        var slide = new DoubleAnimation(distance, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = Ease };
        slide.Completed += (_, _) => element.RenderTransform = Transform.Identity;
        shift.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    // ===== What arrives, leaves or changes place =====
    // The manual's pieces slide along until they click into place; the level's things go by steps, in its own pixels of 4.
    // Everything is where it belongs from the start, and only drawn a little out of it: a list made again halfway,
    // or a page that is left, has nothing to undo.

    private const int Most = 9;           // Rows of a list that move: the others come with them.
    private const double Near = 12;       // How far from its place something starts.
    private static bool Level => ThemeManager.Style == AppStyle.Fase;

    /// <summary>The transform or the clip that is moving an element now.</summary>
    private static readonly DependencyProperty MovingProperty = DependencyProperty.RegisterAttached("Moving", typeof(object), typeof(Motion));
    /// <summary>The animation that a value of its own is in.</summary>
    private static readonly DependencyProperty PlayingProperty = DependencyProperty.RegisterAttached("Playing", typeof(object), typeof(Motion));

    /// <summary>Shows or hides a notice: it arrives in its place, and closes before what is under it goes up.</summary>
    /// <param name="atOnce">It is gone at once: something else takes its place.</param>
    public static void Show(FrameworkElement element, bool show, bool atOnce = false)
    {
        bool leaving = element.Clip is { } cut && cut == element.GetValue(MovingProperty);
        if (show == (element.Visibility == Visibility.Visible && !leaving))
            return;
        if (show || atOnce || !Enabled || !element.IsVisible)
        {
            if (leaving)
                Opened(element);
            element.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show && !leaving)
                Arrive(element);
            return;
        }
        if (leaving)
            return;

        // From the bottom up. The clip is already closed; only the animation holds it open.
        double tall = element.ActualHeight;
        var up = new TranslateTransform(0, -tall);
        var clip = new RectangleGeometry(new Rect(0, 0, element.ActualWidth, tall)) { Transform = up };
        element.SetValue(MovingProperty, clip);
        element.Clip = clip;
        element.IsHitTestVisible = false;
        var close = Path(0, -tall, 0, 130);
        close.Completed += (_, _) =>
        {
            if (element.Clip != clip)
                return;   // Shown again meanwhile.
            Opened(element);
            element.Visibility = Visibility.Collapsed;
            if (element.Parent is Panel panel)
                foreach (var next in panel.Children.OfType<FrameworkElement>().SkipWhile(e => e != element).Where(e => e.IsVisible).Take(Most))
                    Slide(next, 0, Math.Min(Near, tall), 0, 120);
        };
        up.BeginAnimation(TranslateTransform.YProperty, close);
    }

    private static void Opened(FrameworkElement element)
    {
        element.ClearValue(UIElement.ClipProperty);
        element.ClearValue(MovingProperty);
        element.IsHitTestVisible = true;
    }

    /// <summary>One thing that has just appeared: a brick set on its plate from above, or a block that comes up from the ground.</summary>
    public static void Arrive(FrameworkElement element)
    {
        if (Enabled && element.IsLoaded)
            Slide(element, 0, Level ? Near : -10, 0, 160);
    }

    /// <summary>All of a list is new: its rows come in one after another. Going back, they come from the other side.</summary>
    public static void Enter(Panel list, bool back = false)
    {
        if (!Enabled || !list.IsLoaded)
            return;
        list.UpdateLayout();
        var view = View(list);
        int i = 0;
        foreach (var row in list.Children.OfType<FrameworkElement>().Where(r => IsSeen(r, view)).Take(Most))
            Enter(row, i++, back);
    }

    private static void Enter(FrameworkElement row, int i, bool back)
    {
        int wait = 26 * i;
        double from = back ? -Near : Near;
        Slide(row, Level ? 0 : from, Level ? from : 0, wait, 180);
        Meters(row, wait);
    }

    /// <summary>
    /// Around the code that makes a list again (<c>using var rows = Motion.Remake(List);</c>): the new rows come in, and
    /// the ones that were there settle in their new places. A row is known by its Tag. Null when there is nothing to do.
    /// </summary>
    /// <param name="whole">They go all the way from the old place to the new one: for pictures, that can pass over each other.</param>
    public static IDisposable? Remake(FrameworkElement list, bool whole = false) => Enabled && list.IsLoaded ? new Remaking(list, whole) : null;

    private sealed class Remaking(FrameworkElement list, bool whole) : IDisposable
    {
        private readonly List<(object Key, Point At)> _before = Rows(list).Select(r => (Key(r), r.TranslatePoint(new Point(), list))).ToList();

        private static IEnumerable<FrameworkElement> Rows(FrameworkElement list) =>
            (list is ItemsControl items ? (System.Collections.IEnumerable)items.Items : ((Panel)list).Children).OfType<FrameworkElement>().Where(r => r.Visibility == Visibility.Visible);

        private static object Key(FrameworkElement row) => row.Tag ?? row.GetType();

        public void Dispose()
        {
            list.UpdateLayout();   // Before anything is drawn, or it would show for a moment where it ends.
            var view = View(list);
            int moved = 0, added = 0;
            (FrameworkElement? Row, double Far) longest = default;
            foreach (var row in Rows(list))
            {
                if (moved + added >= Most)
                    break;
                var at = row.TranslatePoint(new Point(), list);
                int was = _before.FindIndex(b => b.Key.Equals(Key(row)));
                var from = was < 0 ? default : _before[was].At - at;
                if (was >= 0)
                    _before.RemoveAt(was);   // Two rows may have the same name.
                if (!IsSeen(row, view))
                    continue;
                if (was < 0)
                    Enter(row, added++, back: false);
                else if (from.Length >= 1)
                {
                    moved++;
                    if (whole)
                        Slide(row, from.X, from.Y, 0, 220);
                    else
                        // Words that crossed other words couldn't be read: only the last bit of the way.
                        Slide(row, Math.Clamp(from.X, -Near, Near), Math.Clamp(from.Y, -Near, Near), 0, 140);
                    if (from.Length > longest.Far)
                        longest = (row, from.Length);
                }
            }
            // The one that was pinned passes over the others.
            if (whole && longest.Row is { } top)
                Play(top, Panel.ZIndexProperty, new Int32Animation(1, 1, TimeSpan.FromMilliseconds(220)));
        }
    }

    private static ScrollViewer? View(DependencyObject of)
    {
        for (var at = VisualTreeHelper.GetParent(of); at is not null; at = VisualTreeHelper.GetParent(at))
            if (at is ScrollViewer view)
                return view;
        return null;
    }

    private static bool IsSeen(FrameworkElement row, ScrollViewer? view)
    {
        if (!row.IsVisible)
            return false;
        if (view is null)
            return true;
        double top = row.TranslatePoint(new Point(), view).Y;
        return top < view.ActualHeight && top + row.ActualHeight > 0;
    }

    /// <summary>The meters in a list fill up to what they say.</summary>
    public static void Meters(FrameworkElement of, int wait = 0)
    {
        if (!Enabled)
            return;
        if (of is ProgressBar meter)
        {
            double value = (double)meter.GetAnimationBaseValue(RangeBase.ValueProperty);
            if (value > meter.Minimum)
                Play(meter, RangeBase.ValueProperty, Path(meter.Minimum, value, wait, 200));
        }
        else
            foreach (var child in LogicalTreeHelper.GetChildren(of).OfType<FrameworkElement>().Take(Most))
                Meters(child, wait);
    }

    /// <summary>A progress bar goes on to a new value. Small steps are just set: something long is going on, and drawing would slow it down.</summary>
    public static void Reach(ProgressBar bar, double value)
    {
        double from = bar.Value;
        bar.Value = value;
        if (Enabled && bar.IsVisible && value - from >= 1)
            Play(bar, RangeBase.ValueProperty, Path(from, value, 0, 160));
        else if (value < from)
            bar.BeginAnimation(RangeBase.ValueProperty, null);
    }

    /// <summary>The bars of a chart are built from the ground up, from the first to the last.</summary>
    public static void Build(IEnumerable<FrameworkElement> bars)
    {
        if (!Enabled)
            return;
        var all = bars.Where(b => b.Height >= 4).ToList();   // A day without play is only a line, there from the start.
        for (int i = 0; i < all.Count; i++)
        {
            var bar = all[i];
            var size = new ScaleTransform { CenterY = bar.Height };
            Move(bar, size, ScaleTransform.ScaleYProperty, Path(0, 1, 160 * i / all.Count, 200));
        }
    }

    /// <summary>Animates a property and lets go of it, so that what is set later counts.</summary>
    private static void Play(UIElement element, DependencyProperty property, AnimationTimeline path)
    {
        path.FillBehavior = FillBehavior.Stop;
        path.Completed += (_, _) =>
        {
            if (element.GetValue(PlayingProperty) != path)
                return;   // Another one took its place, and goes on.
            element.ClearValue(PlayingProperty);
            element.BeginAnimation(property, null);
        };
        element.SetValue(PlayingProperty, path);
        element.BeginAnimation(property, path);
    }

    /// <summary>Draws an element out of its place and brings it back.</summary>
    private static void Slide(FrameworkElement element, double x, double y, int wait, int milliseconds)
    {
        var shift = new TranslateTransform();
        if (x != 0 && y != 0)
            shift.BeginAnimation(TranslateTransform.XProperty, Path(x, 0, wait, milliseconds, 4));
        Move(element, shift, y != 0 ? TranslateTransform.YProperty : TranslateTransform.XProperty, Path(y != 0 ? y : x, 0, wait, milliseconds, 4));
    }

    private static void Move(FrameworkElement element, Transform by, DependencyProperty property, DoubleAnimationUsingKeyFrames path)
    {
        // Only elements without a transform of their own; one of these is replaced.
        if (element.RenderTransform is { } own && own != Transform.Identity && own != element.GetValue(MovingProperty))
            return;
        element.SetValue(MovingProperty, by);
        element.RenderTransform = by;
        path.Completed += (_, _) =>
        {
            if (element.RenderTransform != by)
                return;
            element.ClearValue(UIElement.RenderTransformProperty);
            element.ClearValue(MovingProperty);
        };
        by.BeginAnimation(property, path);
    }

    /// <summary>From one value to another, after a wait at the first: smoothly, or in the level by steps of whole pixels.</summary>
    private static DoubleAnimationUsingKeyFrames Path(double from, double to, int wait, int milliseconds, double pixel = 0)
    {
        // It lets go at the end: what is set later counts.
        var path = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        static KeyTime At(double when) => KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(when));
        path.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, At(0)));
        if (!Level)
        {
            path.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, At(wait)));
            path.KeyFrames.Add(new EasingDoubleKeyFrame(to, At(wait + milliseconds), Ease));
            return path;
        }
        int steps = pixel > 0 ? (int)Math.Clamp(Math.Abs(to - from) / pixel, 2, 6) : 5;
        for (int i = 1; i <= steps; i++)
        {
            double value = from + (to - from) * i / steps;
            if (pixel > 0 && i < steps)
                value = Math.Round(value / pixel) * pixel;
            path.KeyFrames.Add(new DiscreteDoubleKeyFrame(value, At(wait + (double)milliseconds * i / steps)));
        }
        return path;
    }
}
