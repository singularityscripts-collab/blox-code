using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace BloxCode.Core;

/// <summary>A window that can be kept over the game.</summary>
public sealed record OpenWindow(IntPtr Handle, int Pid, string Title);

/// <summary>
/// "Fixed window": keeps a guide or a video over the game, see-through if wanted. Only that other
/// window is touched, with what Windows offers for it. Roblox's own never is.
/// </summary>
public static class FixedWindows
{
    /// <summary>The windows on the taskbar, but for Roblox's and Blox Code's.</summary>
    public static List<OpenWindow> List()
    {
        var found = new List<OpenWindow>();
        var names = new Dictionary<int, string>();
        EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window) && GetWindow(window, Owner) == IntPtr.Zero && (Style(window) & ToolWindow) == 0 && !IsCloaked(window))
            {
                string title = TitleOf(window);
                _ = GetWindowThreadProcessId(window, out int pid);
                if (title.Length > 0 && Allowed(pid, names))
                    found.Add(new(window, pid, title));
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static bool Allowed(int pid, Dictionary<int, string> names)
    {
        if (pid == Environment.ProcessId)
            return false;
        if (!names.TryGetValue(pid, out string? name))
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                name = process.ProcessName;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { name = ""; }
            names[pid] = name;
        }
        // The desktop itself is Explorer's "Program Manager".
        return name.Length > 0 && !name.StartsWith("Roblox", StringComparison.OrdinalIgnoreCase) && !name.Equals("BloxCode", StringComparison.OrdinalIgnoreCase)
            && !name.Equals("TextInputHost", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Keeps it over the others. False when Windows doesn't let it: a program run as administrator, or the window is gone.</summary>
    public static bool Fix(FixedWindow window) =>
        IsStill(window) && Answers((IntPtr)window.Handle) && SetWindowPos((IntPtr)window.Handle, TopMost, 0, 0, 0, 0, NoMove | NoSize | NoActivate)
        && (Style((IntPtr)window.Handle) & AlwaysOnTop) != 0;

    public static bool IsOnTop(IntPtr window) => (Style(window) & AlwaysOnTop) != 0;

    /// <summary>How solid it is, 20 to 100%.</summary>
    public static bool SetOpacity(FixedWindow window, int percent)
    {
        var handle = (IntPtr)window.Handle;
        if (!IsStill(window) || !Answers(handle))
            return false;
        if (percent >= 100 && window.AddedLayer)
        {
            SetWindowLong(handle, ExStyle, Style(handle) & ~Layered);
            window.AddedLayer = false;
            return true;
        }
        if ((Style(handle) & Layered) == 0)
        {
            if (percent >= 100)
                return true;
            SetWindowLong(handle, ExStyle, Style(handle) | Layered);
            window.AddedLayer = true;
        }
        return SetLayeredWindowAttributes(handle, 0, (byte)(Math.Clamp(percent, 20, 100) * 255 / 100), Alpha);
    }

    /// <summary>As it was before.</summary>
    public static void Release(FixedWindow window)
    {
        if (!IsStill(window))
            return;
        // One that isn't answering is let go all the same: solid now, and behind the others when it wakes up.
        bool done = SetOpacity(window, 100);
        if (!done && window.AddedLayer)
            SetLayeredWindowAttributes((IntPtr)window.Handle, 0, 255, Alpha);
        if (!window.WasOnTop)
            SetWindowPos((IntPtr)window.Handle, NotTopMost, 0, 0, 0, 0, NoMove | NoSize | NoActivate | (done ? 0 : NoWait));
    }

    /// <summary>Changing a window waits for its program to agree: a frozen one would freeze Blox Code with it.</summary>
    private static bool Answers(IntPtr window) => SendMessageTimeout(window, 0, 0, 0, AbortIfHung, 1000, out _) != 0;

    /// <summary>Windows reuses the numbers of closed windows: the same number in the same program is taken for the same window.</summary>
    public static bool IsStill(FixedWindow window) =>
        IsWindow((IntPtr)window.Handle) && GetWindowThreadProcessId((IntPtr)window.Handle, out int pid) != 0 && pid == window.Pid;

    private static string TitleOf(IntPtr window)
    {
        var text = new StringBuilder(200);
        _ = GetWindowText(window, text, text.Capacity);
        return text.ToString().Trim();
    }

    // A store app that is suspended has a window that counts as visible and isn't.
    private static bool IsCloaked(IntPtr window) => DwmGetWindowAttribute(window, 14, out int cloaked, 4) == 0 && cloaked != 0;

    private static int Style(IntPtr window) => GetWindowLong(window, ExStyle);

    /// <summary>The window in front, and whose it is.</summary>
    public static (IntPtr Window, int Pid) Foreground()
    {
        var window = GetForegroundWindow();
        _ = GetWindowThreadProcessId(window, out int pid);
        return (window, pid);
    }

    /// <summary>The inside of a window, in screen pixels; null when it is minimized or gone.</summary>
    /// <summary>The same, and null too for a window that is hidden, or on another of Windows' desktops.</summary>
    public static (int Left, int Top, int Right, int Bottom)? Seen(IntPtr window) =>
        IsWindowVisible(window) && !IsCloaked(window) ? Inside(window) : null;

    public static (int Left, int Top, int Right, int Bottom)? Inside(IntPtr window)
    {
        var corner = new Point();
        return !IsIconic(window) && GetClientRect(window, out var rect) && ClientToScreen(window, ref corner) && rect.Right > 0
            ? (corner.X, corner.Y, corner.X + rect.Right, corner.Y + rect.Bottom) : null;
    }

    private const int ExStyle = -20, ToolWindow = 0x80, AlwaysOnTop = 0x8, Layered = 0x80000, Alpha = 2;
    private const uint Owner = 4, NoSize = 1, NoMove = 2, NoActivate = 0x10, NoWait = 0x4000, AbortIfHung = 2;
    private static readonly IntPtr TopMost = -1, NotTopMost = -2;

    private struct Point { public int X, Y; }
    private struct Rect { public int Left, Top, Right, Bottom; }
    private delegate bool Each(IntPtr window, IntPtr data);

    [DllImport("user32.dll")] private static extern bool EnumWindows(Each each, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint which);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr window, int color, byte alpha, int flags);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr w, IntPtr l, uint flags, uint milliseconds, out IntPtr result);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}
