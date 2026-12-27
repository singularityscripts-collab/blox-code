using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace BloxCode.Linux.UI;

/// <summary>
/// The timer of something that moves. It only runs while somebody may be looking: the element is on
/// screen and its window isn't minimised and is the one in use. The window that opens Roblox is there
/// to be watched from another program, so that one goes on without being in use.
/// </summary>
internal sealed class Beat
{
    private readonly Control _of;
    private readonly DispatcherTimer _timer;
    private readonly Action _rest;
    private readonly List<Visual> _above = new();   // Whatever could hide it: a control doesn't hear when its parent is hidden.
    private Window? _window;
    private bool _wanted;

    /// <param name="rest">Puts it in a pose to stand still in.</param>
    public Beat(Control of, int milliseconds, Action tick, Action rest)
    {
        (_of, _rest) = (of, rest);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        _timer.Tick += (_, _) => tick();
        of.AttachedToVisualTree += (_, _) => Follow(TopLevel.GetTopLevel(of) as Window);
        of.DetachedFromVisualTree += (_, _) => Follow(null);
    }

    public bool Wanted
    {
        get => _wanted;
        set
        {
            _wanted = value;
            Sync();
        }
    }

    private void Follow(Window? window)
    {
        foreach (var visual in _above)
            visual.PropertyChanged -= OnChanged;
        _above.Clear();
        if (_window is not null)
        {
            _window.Activated -= OnWindow;
            _window.Deactivated -= OnWindow;
        }
        _window = window;
        if (window is not null)
        {
            _above.AddRange(_of.GetSelfAndVisualAncestors());
            foreach (var visual in _above)
                visual.PropertyChanged += OnChanged;
            window.Activated += OnWindow;
            window.Deactivated += OnWindow;
        }
        Sync();
    }

    private void OnChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Visual.IsVisibleProperty || e.Property == Window.WindowStateProperty)
            Sync();
    }

    private void OnWindow(object? sender, EventArgs e) => Sync();

    private void Sync()
    {
        bool runs = _wanted && _window is { WindowState: not WindowState.Minimized } window && _of.IsEffectivelyVisible
            && (window.IsActive || window is LaunchWindow);
        if (runs == _timer.IsEnabled)
            return;
        _timer.IsEnabled = runs;
        if (!runs)
            _rest();
    }
}
