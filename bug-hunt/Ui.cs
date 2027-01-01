using System.Windows;
using System.Windows.Threading;
using BloxCode.Core;

namespace BugHunt;

/// <summary>Blox Code's App with its styles, on a thread of its own, for checks that need real windows. A program has only one App.</summary>
internal static class Ui
{
    private static Dispatcher? _thread;

    /// <summary>Runs there and waits for it; what it throws comes out here.</summary>
    public static void Do(Action body)
    {
        _thread ??= Start();
        var work = _thread.InvokeAsync(body);
        if (!((Task)work.Task).ContinueWith(_ => { }).Wait(TimeSpan.FromSeconds(20)))
            throw new TimeoutException("não respondeu");
        work.Task.GetAwaiter().GetResult();
    }

    /// <summary>Where nobody sees it, and without taking the keyboard from whoever is using the PC.</summary>
    public static T Hidden<T>(T window) where T : Window
    {
        (window.WindowStartupLocation, window.Left, window.Top, window.ShowInTaskbar, window.ShowActivated) = (WindowStartupLocation.Manual, -4000, -4000, false, false);
        window.Show();
        Settle();
        return window;
    }

    /// <summary>Until everything asked for so far was laid out and done.</summary>
    public static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    private static Dispatcher Start()
    {
        var started = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            try
            {
                // Only its styles: started for real, it would open the menu.
                var hooks = Dispatcher.CurrentDispatcher.Hooks;
                void Drop(object? s, DispatcherHookEventArgs e) => e.Operation.Abort();
                hooks.OperationPosted += Drop;
                var app = new BloxCode.App();
                hooks.OperationPosted -= Drop;
                app.InitializeComponent();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                BloxCode.UI.ThemeManager.Apply(AppTheme.Dark);
                started.SetResult(Dispatcher.CurrentDispatcher);
            }
            catch (Exception ex)
            {
                started.SetException(ex);
                return;
            }
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return started.Task.GetAwaiter().GetResult();
    }
}
