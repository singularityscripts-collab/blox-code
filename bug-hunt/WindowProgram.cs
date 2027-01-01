using System.IO;
using System.Windows;

namespace BugHunt;

/// <summary>
/// This same program again, as a pretend OBS: one window where nobody sees it, and what it does when asked to close.
/// It writes the file it was given when it ends by itself; ended by force, it can't.
/// </summary>
internal static class WindowProgram
{
    /// <param name="how">"asks": stays open with its question; "saves": takes its time; "tray": hides and goes on.</param>
    public static int Run(string how, string sign)
    {
        var thread = new Thread(() =>
        {
            var window = new Window { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = -4000, Width = 200, Height = 100, ShowInTaskbar = false, ShowActivated = false };
            window.Closing += (_, e) =>
            {
                if (how == "saves")
                {
                    Thread.Sleep(6500);
                    File.WriteAllText(sign, "salvo");
                    return;
                }
                e.Cancel = true;
                if (how == "tray")
                    window.Hide();
            };
            window.Loaded += (_, _) => File.WriteAllText(sign + ".pronto", "");
            new System.Windows.Application().Run(window);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return 0;
    }
}
