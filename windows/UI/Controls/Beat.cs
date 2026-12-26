using System.Windows;
using System.Windows.Threading;

namespace BloxCode.UI;

/// <summary>
/// The timer of something that moves. It only runs while somebody may be looking: the element is on
/// screen and its window isn't minimised and is the one in use. The window that opens Roblox and the
/// notices are there to be watched from another program, so those go on without being in use.
/// </summary>
internal sealed class Beat
{
    private readonly FrameworkElement _of;
    private readonly DispatcherTimer _timer;
    private readonly Action _rest;
    private Window? _window;
    private bool _wanted;

    /// <param name="rest">Puts it in a pose to stand still in.</param>
    public Beat(FrameworkElement of, int milliseconds, Action tick, Action rest)
    {
        (_of, _rest) = (of, rest);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        _timer.Tick += (_, _) => tick();
        of.Loaded += (_, _) => Follow(Window.GetWindow(of));
        of.Unloaded += (_, _) => Follow(null);
        of.IsVisibleChanged += (_, _) => Sync();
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
        if (_window is not null)
        {
            _window.StateChanged -= OnWindow;
            _window.Activated -= OnWindow;
            _window.Deactivated -= OnWindow;
        }
        _window = window;
        if (window is not null)
        {
            window.StateChanged += OnWindow;
            window.Activated += OnWindow;
            window.Deactivated += OnWindow;
        }
        Sync();
    }

    private void OnWindow(object? sender, EventArgs e) => Sync();

    private void Sync()
    {
        bool runs = _wanted && _of.IsVisible && _window is { WindowState: not WindowState.Minimized } window
            && (window.IsActive || window is BootstrapperWindow or ToastWindow);
        if (runs == _timer.IsEnabled)
            return;
        _timer.IsEnabled = runs;
        if (!runs)
            _rest();
    }
}
