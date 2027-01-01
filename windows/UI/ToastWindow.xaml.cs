using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>A short notice in the bottom-right corner (e.g. where the server is) that fades out by itself.</summary>
public partial class ToastWindow : Window
{
    private static readonly List<ToastWindow> Shown = new();   // The oldest first.
    private readonly DispatcherTimer _hide;

    private readonly string? _copy;
    private readonly Action? _run;
    private bool _leaving;

    private ToastWindow(Notice notice)
    {
        InitializeComponent();
        Localizer.Apply(this);
        TitleText.Text = notice.Title;
        BodyText.Text = notice.Body;
        (_copy, _run) = (notice.Copy, notice.Run);
        bool acts = _copy is not null || _run is not null;
        if (acts)
        {
            ActionButton.Content = notice.Button ?? L.T("Copy");
            ActionButton.Visibility = Visibility.Visible;
        }
        Mascot.IsAnimated = Store.Settings.AnimateMascot;

        _hide = new DispatcherTimer { Interval = notice.Stay ?? TimeSpan.FromSeconds(acts ? 12 : 7) };
        _hide.Tick += (_, _) => FadeOut();
        // Not while the pointer is on it: somebody is reading, or on the way to its button.
        MouseEnter += (_, _) => _hide.Stop();
        MouseLeave += (_, _) =>
        {
            if (!_leaving)
                _hide.Start();
        };
        SourceInitialized += (_, _) => MakeNonActivating();
        Loaded += (_, _) =>
        {
            if (Motion.Enabled)
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            else
                Opacity = 1;
            _hide.Start();
        };
    }

    /// <summary>
    /// Shows the notice. One still on screen moves up when it waits for an answer (its button does
    /// something), and is replaced otherwise. With a button, it stays a little longer.
    /// </summary>
    public static void Show(Notice notice)
    {
        foreach (var toast in Shown.Where(t => t._run is null).ToList())
            toast.Close();
        var fresh = new ToastWindow(notice);
        if (notice.Sound)
            System.Media.SystemSounds.Asterisk.Play();
        fresh.Closed += (_, _) => Shown.Remove(fresh);
        fresh.Show();   // Still see-through, so nobody sees it jump to its corner.
        fresh.PlaceInCorner();
        // Those that still wait make room, each keeping its place in the pile.
        foreach (var toast in Shown.ToList())
            if ((toast.Top -= fresh.ActualHeight) < SystemParameters.WorkArea.Top)
                toast.Close();
        Shown.Add(fresh);
    }

    private void PlaceInCorner()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 8;
        Top = area.Bottom - ActualHeight - 8;
    }

    private void FadeOut()
    {
        _hide.Stop();
        _leaving = true;
        if (!Motion.Enabled)
        {
            Close();
            return;
        }
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(260));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }

    private void OnClick(object sender, MouseButtonEventArgs e) => FadeOut();

    private async void OnAction(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ActionButton.IsEnabled = false;
        if (_run is not null)
        {
            Close();
            _run();
            return;
        }
        bool copied = await CopyAsync(_copy!);
        ActionButton.IsEnabled = true;
        if (!copied)
        {
            // Another program holds the clipboard; say so rather than pretend.
            ActionButton.Content = L.T("Clipboard busy, try again");
            return;
        }
        ActionButton.Content = L.T("Copied");
        // A moment to read "Copied", then out of the way, with the pointer still on the button too.
        _hide.Stop();
        _hide.Interval = TimeSpan.FromSeconds(1.5);
        _hide.Start();
    }

    /// <summary>
    /// Puts text on the clipboard from a thread of its own, giving up after two seconds: a
    /// clipboard manager that doesn't answer must not freeze the notice (or the launch window it
    /// shares a thread with).
    /// </summary>
    public static Task<bool> CopyAsync(string text)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Clipboard.SetDataObject(text, copy: true);
                done.TrySetResult(true);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or System.Runtime.InteropServices.ExternalException)
            {
                Logger.Warn("ToastWindow::Copy", ex.Message);
                done.TrySetResult(false);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task.WaitAsync(TimeSpan.FromSeconds(2)).ContinueWith(t => t.IsCompletedSuccessfully && t.Result, TaskScheduler.Default);
    }

    // WS_EX_NOACTIVATE keeps keyboard focus in Roblox; WS_EX_TOOLWINDOW keeps it out of Alt+Tab.
    private void MakeNonActivating()
    {
        const int GwlExStyle = -20, WsExNoActivate = 0x08000000, WsExToolWindow = 0x00000080;
        var hwnd = new WindowInteropHelper(this).Handle;
        SetWindowLong(hwnd, GwlExStyle, GetWindowLong(hwnd, GwlExStyle) | WsExNoActivate | WsExToolWindow);
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
