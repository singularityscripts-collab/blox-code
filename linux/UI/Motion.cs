using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>
/// The interface's animations: what arrives or changes slides into its place, once and shortly. In the manual a
/// piece glides and clicks in; in the level it goes in steps of four pixels, like everything there. Nothing fades in:
/// hiding a page to show it again is an empty sheet for a moment, a flash. Off when the user turned animations off in Appearance.
/// </summary>
public static class Motion
{
    private const int Frame = 40;   // The level's picture changes 25 times a second.
    private const int Most = 8;     // How many rows of a list move; the rest are just there.

    public static bool Enabled => Store.Settings.Animations;

    private static bool Level => ThemeManager.Style == AppStyle.Fase;

    // ===== One timer for everything that moves; it stops with the last of them =====

    private sealed class Move
    {
        public required Control Of;
        public required int Delay, Time;
        public required Action<double> Show;
        public required long Asked;
        public long Start = -1;
        public double Last;
    }

    private static readonly List<Move> Moves = new();
    internal static Func<long> Now = () => Environment.TickCount64;
    private static DispatcherTimer? _timer;

    /// <summary>How many things are moving, for the self-test.</summary>
    internal static int Running => _timer is { IsEnabled: true } ? Math.Max(1, Moves.Count) : 0;

    /// <summary>
    /// Shows 0 now and goes to 1 once the control is on screen. 1 is always shown in the end, and leaves everything as if
    /// nothing had moved: also when the control goes away, moves again or animations are turned off halfway.
    /// </summary>
    internal static void Run(Control of, int delay, int time, Action<double> show)
    {
        End(of);
        if (!Enabled)
        {
            show(1);
            return;
        }
        show(0);
        Moves.Add(new Move { Of = of, Delay = delay, Time = time, Show = show, Asked = Now() });
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
            _timer.Tick += (_, _) => Tick();
        }
        _timer.Start();
    }

    private static void End(Control of)
    {
        if (Moves.Find(m => m.Of == of) is not { } move)
            return;
        Moves.Remove(move);
        move.Show(1);
    }

    private static void Tick()
    {
        long now = Now();
        foreach (var move in Moves.ToArray())
        {
            bool there = move.Of.IsLoaded;
            if (move.Start < 0 && there)
                move.Start = now + move.Delay;   // Making the page isn't part of the time.
            double part = move.Start < 0 ? 0 : Math.Max(0, (now - move.Start) / (double)move.Time);
            // Gone, or made and never shown.
            if (part >= 1 || !Enabled || !there && (move.Start >= 0 || now - move.Asked > 1000))
            {
                Moves.Remove(move);
                move.Show(1);
                continue;
            }
            int frames = Math.Max(2, move.Time / Frame);
            // The level's first step comes at once, with the click.
            if (move.Start >= 0 && now >= move.Start)
                part = Level ? Math.Floor(part * frames + 1) / (frames + 1) : 1 - Math.Pow(1 - part, 3);
            if (part != move.Last)
                move.Show(move.Last = part);
        }
        if (Moves.Count == 0)
            _timer!.Stop();
    }

    /// <summary>In the level, whole steps of its pixels.</summary>
    internal static double Step(double length, double pixel = 4) => Level ? Math.Round(length / pixel) * pixel : length;

    // ===== What moves =====

    /// <summary>Animates a page that was just put on screen: its top-level blocks rise into place, the lower ones from further.</summary>
    public static void EnterPage(Control page)
    {
        if (!Enabled)
            return;
        if (Blocks(page) is not { } blocks)
        {
            Slide(page, new Vector(0, 8));
            return;
        }
        // The level's are layers of one ground, with no gaps between them.
        int i = 0;
        foreach (var block in blocks.Children.Take(Most))
            Slide(block, new Vector(0, Level ? 12 : 8 + 3 * i++));
    }

    /// <summary>From that far off to its place. Controls with transitions or transforms of their own are left alone.</summary>
    public static void Slide(Control? control, Vector from, int delay = 0, int time = 220, bool over = false)
    {
        if (!Enabled || control is null)
            return;
        End(control);
        if (control.Transitions is { Count: > 0 } || control.RenderTransform is not null)
            return;
        var shift = new TranslateTransform();
        Run(control, delay, time, t =>
        {
            if (t >= 1)
            {
                // Handed back untouched.
                control.ClearValue(Visual.RenderTransformProperty);
                if (over)
                    control.ClearValue(Visual.ZIndexProperty);
                return;
            }
            (shift.X, shift.Y) = (Step(from.X * (1 - t)), Step(from.Y * (1 - t)));
            control.RenderTransform = shift;
            if (over)
                control.ZIndex = 1;
        });
    }

    /// <summary>What was just chosen sits down in its place.</summary>
    public static void Press(Control? control) => Slide(control, new Vector(0, -4), time: 120);

    /// <summary>A mark that shows while the pointer is there comes in from the edge, every time.</summary>
    public static void Pop(Control mark, Vector from) => mark.PropertyChanged += (_, e) =>
    {
        if (e.Property == Visual.IsVisibleProperty && mark.IsVisible && mark.IsLoaded)
            Slide(mark, from, time: 120);
    };

    /// <summary>A row's description says something new, the answer to a click on it.</summary>
    public static void Say(Control row) =>
        Slide(row.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "Under"), new Vector(12, 0));

    /// <summary>The bars of a chart just drawn grow from its bottom, from left to right; the days it had already, from what they were.</summary>
    public static void Raise(Panel chart)
    {
        var bars = chart.Children.Select(c => c is Border { Child: Control bar } ? bar : c).Where(c => c is Border or EmptyDay).ToList();
        var tall = bars.Select(b => b is EmptyDay ? EmptyDay.Tall : b.Height).ToArray();
        var was = chart.Tag is double[] old && old.Length == tall.Length ? old : new double[tall.Length];
        chart.Tag = tall;
        // A day without play is a line: that one is just there.
        var growing = Enumerable.Range(0, bars.Count).Where(i => tall[i] > 2 && tall[i] != was[i]).ToList();
        for (int n = 0; n < growing.Count; n++)
        {
            int i = growing[n], delay = n * 120 / growing.Count;
            // The outline of a missing part isn't stretched, it is put there.
            if (bars[i] is EmptyDay && !Level)
                Slide(bars[i], new Vector(0, 12), delay, 200);
            else
                Grow(bars[i], was[i], tall[i], delay);
        }
    }

    private static void Grow(Control bar, double from, double height, int delay)
    {
        var size = new ScaleTransform();
        Run(bar, delay, 220, t =>
        {
            if (t >= 1)
            {
                bar.ClearValue(Visual.RenderTransformProperty);
                bar.ClearValue(Visual.RenderTransformOriginProperty);
                return;
            }
            size.ScaleY = Math.Max(Step(from + (height - from) * t, 8) / height, 0.001);   // One block over another.
            bar.RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative);
            bar.RenderTransform = size;
        });
    }

    // ===== Lists =====

    /// <summary>
    /// For the length of a method that makes a list again: what was in it goes from where it was to its new place, what is
    /// new arrives from <paramref name="from"/>, and meters go from what they said. Only what is in sight.
    /// </summary>
    /// <param name="key">The same for the same thing in the old list and in the new one.</param>
    /// <param name="enters">Also the first time, on a page or window still being made.</param>
    /// <param name="travels">Something that goes over others goes all the way; otherwise it only comes from that side.</param>
    public static IDisposable? Rebuilding(Panel? list, Func<Control, object?> key, Vector from, bool enters = false, bool travels = false) =>
        !Enabled || list is null || !list.IsLoaded && !enters ? null : new Rebuild(list, key, from, travels);

    private sealed class Rebuild : IDisposable
    {
        private readonly Panel _list;
        private readonly Func<Control, object?> _key;
        private readonly Vector _from;
        private readonly bool _travels;
        private readonly Dictionary<object, (Point At, int Index, double Part)> _was = new();

        public Rebuild(Panel list, Func<Control, object?> key, Vector from, bool travels)
        {
            (_list, _key, _from, _travels) = (list, key, from, travels);
            for (int i = 0; i < list.Children.Count; i++)
                if (list.Children[i] is var child && key(child) is { } name)
                    _was[name] = (child.Bounds.Position + (child.RenderTransform is TranslateTransform t ? new Vector(t.X, t.Y) : default), i, MeterOf(child)?.Shown ?? 0);
        }

        public void Dispose()
        {
            var seen = new Rect(0, 0, double.PositiveInfinity, double.PositiveInfinity);
            if (_list.IsLoaded)
            {
                _list.UpdateLayout();   // Now, so that no picture is drawn of the new places before they are gone to.
                if (_list.FindAncestorOfType<ScrollViewer>() is { } scroll && _list.TranslatePoint(default, scroll) is { } at)
                    seen = new Rect(new Point(-at.X, -at.Y), scroll.Bounds.Size);
            }
            // The one that went over more than one other, if there is only one.
            int Far(Control c, int i) => _key(c) is { } k && _was.TryGetValue(k, out var w) ? Math.Abs(w.Index - i) : 0;
            var far = _travels ? _list.Children.Where((c, i) => Far(c, i) > 1).Take(2).ToList() : new();
            int moved = 0;
            for (int i = 0; i < _list.Children.Count && moved < Most; i++)
            {
                var child = _list.Children[i];
                if (_list.IsLoaded && !seen.Intersects(child.Bounds))
                    continue;
                (Point At, int Index, double Part) was = default;
                bool known = _key(child) is { } name && _was.TryGetValue(name, out was);
                if (!known)
                {
                    Slide(child, _from, moved * 24, 200);
                    MeterOf(child)?.Fill(0, moved * 24);
                    moved++;
                    continue;
                }
                MeterOf(child)?.Fill(was.Part, 0);
                Vector off = was.At - child.Bounds.Position;
                if (off.Length < 1)
                    continue;
                bool one = far.Count == 1 && far[0] == child;
                // On to another line, or over others: only the end of the way, so that no words are on others.
                double way = _travels ? Math.Abs(off.Y) > 24 ? 24 : off.Length : 12;
                if (!one && off.Length > way)
                    off = off / off.Length * way;
                Slide(child, off, over: one);
                moved++;
            }
        }

        private static Meter? MeterOf(Control row) => row as Meter ?? row.GetLogicalDescendants().OfType<Meter>().FirstOrDefault();
    }

    /// <summary>The panel holding a page's sections: the first panel inside its scroll viewer.</summary>
    private static Panel? Blocks(Control page)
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
}
