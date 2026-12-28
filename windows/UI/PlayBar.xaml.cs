using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>The small bar over the game: the time, how long you have been playing and how the PC is doing.</summary>
public partial class PlayBar : Window
{
    private const int Gap = 10;   // To the edge of the game, in screen pixels.

    public PlayBar()
    {
        InitializeComponent();
        // Off the screen until PlaceIn knows where the game is.
        (WindowStartupLocation, Left, Top) = (WindowStartupLocation.Manual, -10000, -10000);
        SourceInitialized += (_, _) =>
        {
            // TRANSPARENT: clicks fall through to the game. NOACTIVATE and TOOLWINDOW: never in front, never in Alt+Tab.
            var handle = new WindowInteropHelper(this).Handle;
            SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x20 | 0x08000000 | 0x80);
        };
    }

    /// <summary>What it says, one piece for each thing that is on.</summary>
    public static List<string> Texts(BarOptions options, DateTime now, TimeSpan? played, int cpu, int memory, (int Percent, bool Charging)? battery)
    {
        var texts = new List<string>();
        if (options.Clock)
            texts.Add(now.ToString("HH:mm"));
        if (options.Session && played is { } time)
            texts.Add(GameHistory.Duration(time));
        if (options.Cpu)
            texts.Add(L.F($"CPU {cpu}%"));
        if (options.Memory)
            texts.Add(L.F($"RAM {memory}%"));
        if (options.Battery && battery is { } left)
            texts.Add(left.Charging ? L.F($"Battery {left.Percent}%, charging") : L.F($"Battery {left.Percent}%"));
        return texts;
    }

    public void Say(List<string> texts)
    {
        while (Items.Children.Count > texts.Count)
            Items.Children.RemoveAt(Items.Children.Count - 1);
        while (Items.Children.Count < texts.Count)
        {
            var piece = new TextBlock { Margin = new Thickness(Items.Children.Count == 0 ? 0 : 14, 0, 0, 0) };
            piece.SetResourceReference(StyleProperty, "Text.H2");
            Items.Children.Add(piece);
        }
        for (int i = 0; i < texts.Count; i++)
        {
            var piece = (TextBlock)Items.Children[i];
            if (piece.Text != texts[i])
                piece.Text = texts[i];
        }
    }

    /// <summary>In a corner of the game's window, given in screen pixels.</summary>
    public void PlaceIn((int Left, int Top, int Right, int Bottom) game, BarCorner corner)
    {
        UpdateLayout();
        var handle = new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(handle, out var me))
            return;
        var (x, y) = Place(game, me.Right - me.Left, me.Bottom - me.Top, corner);
        if (x != me.Left || y != me.Top)
            SetWindowPos(handle, -1, x, y, 0, 0, 0x1 | 0x10);   // NOSIZE | NOACTIVATE
    }

    public static (int X, int Y) Place((int Left, int Top, int Right, int Bottom) game, int width, int height, BarCorner corner) => (
        corner is BarCorner.TopLeft or BarCorner.BottomLeft ? game.Left + Gap : game.Right - width - Gap,
        corner is BarCorner.TopLeft or BarCorner.TopRight ? game.Top + Gap : game.Bottom - height - Gap);

    private struct Edges { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Edges edges);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
