using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>Puts a <see cref="NewYearSky"/> on screen, over a <see cref="SceneView"/>: its timer, its clicks and its colours.</summary>
public sealed class FireworkSky : ThemedElement
{
    private static readonly IBrush[] Night = Brushes(NewYearSky.Night), Sunrise = Brushes(NewYearSky.Sunrise);
    private static readonly Cursor Hand = new(StandardCursorType.Hand);

    private readonly Beat _beat;

    public FireworkSky()
    {
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
        ClipToBounds = true;
        _beat = new Beat(this, NewYearSky.Pace, Next, Rest);
        Loaded += (_, _) => Refresh();
        SizeChanged += (_, e) => Sky.Width = e.NewSize.Width;
        IsHitTestVisible = false;
    }

    public NewYearSky Sky { get; } = new();

    /// <summary>The count and the big show began or ended: they go over the rest of the page.</summary>
    public event Action<bool>? GrandChanged;

    private bool _grand;

    /// <summary>After something was launched, or a setting changed.</summary>
    public void Refresh()
    {
        Sky.Still = !Motion.Enabled;
        _beat.Wanted = Sky.Alive;
        InvalidateVisual();
    }

    private void Rest()
    {
        Sky.Rest();
        Tell();
    }

    private void Tell()
    {
        if (Sky.Grand != _grand)
            GrandChanged?.Invoke(_grand = Sky.Grand);
        InvalidateVisual();
    }

    private void Next()
    {
        Sky.Step();
        Tell();
        if (!Sky.Alive)
            _beat.Wanted = false;
    }

    public override void Render(DrawingContext dc)
    {
        if (Sky.Home)
            dc.DrawRectangle(Avalonia.Media.Brushes.Transparent, null, new Rect(0, 0, Bounds.Width, Math.Max(0, Math.Min(Bounds.Height, Sky.Ground))));   // To be clicked on.
        var colours = ThemeManager.IsDark ? Night : Sunrise;
        Sky.Paint((x, y, w, h, colour) => dc.DrawRectangle(colours[colour], null, new Rect(x, y, w, h)));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        Cursor = Sky.IsThing(at.X, at.Y) ? Hand : null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        var at = e.GetPosition(this);
        Sky.Click(at.X, at.Y);
        Refresh();
        e.Handled = true;
    }

    private static IBrush[] Brushes(string[] colours) => colours.Select(c => BitMascot.Frozen(Color.Parse(c))).ToArray();
}
