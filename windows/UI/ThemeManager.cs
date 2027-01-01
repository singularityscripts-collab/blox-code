using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using BloxCode.Core;
using Microsoft.Win32;

namespace BloxCode.UI;

/// <summary>
/// The interface's styles, each light or dark. The application merges three dictionaries:
/// [0] the palette (Themes\Manual|Fase|Virada.Light|Dark.xaml), [1] how controls are built, the same in both
/// (Themes\Styles.xaml), [2] the style's look: fonts, sizes, fills (Themes\Manual|Fase.xaml). Colours
/// are dynamic resources, so light and dark change on the spot; the look is static, so another style
/// needs its windows made again (<see cref="MainWindow.Reopen"/>). Virada is the level with another palette and scenery.
/// </summary>
public static class ThemeManager
{
    public static bool IsDark { get; private set; }

    /// <summary>The style on screen: the saved one, once <see cref="Apply"/> has run.</summary>
    public static AppStyle Style { get; private set; } = AppStyle.Manual;   // What App.xaml starts with.

    /// <summary>The pixel level or a dress of it: notched corners, the sky over the pages.</summary>
    public static bool IsLevel => Style != AppStyle.Manual;

    /// <summary>The level on New Year's Eve.</summary>
    public static bool IsNewYear => Style == AppStyle.Virada;

    /// <summary>Puts the saved style on screen, light or dark.</summary>
    /// <returns>True when the style changed: windows already open have to be made again.</returns>
    public static bool Apply(AppTheme theme)
    {
        IsDark = theme switch
        {
            AppTheme.Dark => true,
            AppTheme.Light => false,
            _ => SystemPrefersDark(),
        };
        bool restyled = Style != Store.Settings.Style;
        Style = Store.Settings.Style;

        var dictionaries = Application.Current.Resources.MergedDictionaries;
        dictionaries[0] = Palette(Style, IsDark);
        if (restyled)
            dictionaries[2] = Load(IsLevel ? "Fase" : "Manual");
        ApplyGold();
        ApplyAccent(Store.Settings.Accent);

        foreach (Window window in Application.Current.Windows)
            ApplyChrome(window);
        return restyled;
    }

    /// <summary>A style's colours: also set on an element, to draw it in another style than the app's.</summary>
    public static ResourceDictionary Palette(AppStyle style, bool dark) => Load($"{style}.{(dark ? "Dark" : "Light")}");

    private static ResourceDictionary Load(string name) =>
        new() { Source = new Uri($"pack://application:,,,/BloxCode;component/UI/Themes/{name}.xaml") };

    private static bool _gold;

    /// <summary>Bit in gold, until Blox Code closes: what the old cheat code does in the New Year's Eve style.</summary>
    public static void Gild()
    {
        _gold = true;
        ApplyGold();
    }

    private static void ApplyGold()
    {
        if (_gold && IsNewYear)
            Application.Current.Resources["Brush.Mascot"] = Brush("#F2B92E");
        else
            Application.Current.Resources.Remove("Brush.Mascot");
    }

    // ===== Accent colours =====

    private static readonly string[] AccentKeys = { "Brush.Accent", "Brush.AccentFill", "Brush.AccentHover", "Brush.AccentShade", "Brush.OnAccent" };

    /// <summary>What the manual also paints with the accent; the level keeps its own colours there.</summary>
    private static readonly (string Key, string Same)[] ManualAccentKeys =
        { ("Brush.Selected", "Brush.AccentFill"), ("Brush.OnSelected", "Brush.OnAccent"), ("Brush.AccentLine", "Brush.AccentFill") };

    /// <summary>The values of <see cref="AccentKeys"/> for each colour, by style and theme. Checked for contrast on every ground they are used on.</summary>
    private static readonly Dictionary<(AccentColor, AppStyle, bool Dark), string> Accents = new()
    {
        [(AccentColor.Sky, AppStyle.Manual, false)] = "#00687F #00687F #00546A #00546A #FFFFFF",
        [(AccentColor.Sky, AppStyle.Manual, true)] = "#9AD8F7 #7CCBF2 #9AD8F7 #4FA3CC #17212B",
        [(AccentColor.Sky, AppStyle.Fase, false)] = "#CDF5F0 #8FDCD4 #B4E8DC #4FB0A5 #2B1512",
        [(AccentColor.Sky, AppStyle.Fase, true)] = "#8FDCD4 #8FDCD4 #B4E8DC #4FB0A5 #2B1512",
        [(AccentColor.Violet, AppStyle.Manual, false)] = "#6740C8 #6740C8 #5331A8 #5331A8 #FFFFFF",
        [(AccentColor.Violet, AppStyle.Manual, true)] = "#DDD2FF #C3AEFF #D3C4FF #9A82E0 #17212B",
        [(AccentColor.Violet, AppStyle.Fase, false)] = "#EEE5FF #CBB6FF #DCCDFF #9A82D6 #2B1512",
        [(AccentColor.Violet, AppStyle.Fase, true)] = "#CBB6FF #CBB6FF #DCCDFF #9A82D6 #2B1512",
        [(AccentColor.Rose, AppStyle.Manual, false)] = "#B8264A #B8264A #981C3B #981C3B #FFFFFF",
        [(AccentColor.Rose, AppStyle.Manual, true)] = "#FFCCD6 #FF9DAF #FFBDC9 #D9748A #17212B",
        [(AccentColor.Rose, AppStyle.Fase, false)] = "#FFE1E7 #FFA9BA #FFC2CE #D9748A #2B1512",
        [(AccentColor.Rose, AppStyle.Fase, true)] = "#FFA9BA #FFA9BA #FFC2CE #D9748A #2B1512",
        [(AccentColor.Amber, AppStyle.Manual, false)] = "#8F5200 #8F5200 #764300 #764300 #FFFFFF",
        [(AccentColor.Amber, AppStyle.Manual, true)] = "#FFD0A1 #FFA756 #FFC48A #D97F2B #17212B",
        [(AccentColor.Amber, AppStyle.Fase, false)] = "#FFE3C2 #FFA64D #FFBE7D #C97420 #2B1512",
        [(AccentColor.Amber, AppStyle.Fase, true)] = "#FFB066 #FFA64D #FFBE7D #C97420 #2B1512",
        [(AccentColor.Sky, AppStyle.Virada, false)] = "#CDF5F0 #8FDCD4 #B4E8DC #4FB0A5 #2A1633",
        [(AccentColor.Sky, AppStyle.Virada, true)] = "#8FDCD4 #8FDCD4 #B4E8DC #4FB0A5 #1A1030",
        [(AccentColor.Violet, AppStyle.Virada, false)] = "#EEE5FF #CBB6FF #DCCDFF #9A82D6 #2A1633",
        [(AccentColor.Violet, AppStyle.Virada, true)] = "#CBB6FF #CBB6FF #DCCDFF #9A82D6 #1A1030",
        [(AccentColor.Rose, AppStyle.Virada, false)] = "#FFE1E7 #FFA9BA #FFC2CE #D9748A #2A1633",
        [(AccentColor.Rose, AppStyle.Virada, true)] = "#FFA9BA #FFA9BA #FFC2CE #D9748A #1A1030",
        [(AccentColor.Amber, AppStyle.Virada, false)] = "#FFE3C2 #FFA64D #FFBE7D #C97420 #2A1633",
        [(AccentColor.Amber, AppStyle.Virada, true)] = "#FFB066 #FFA64D #FFBE7D #C97420 #1A1030",
    };

    /// <summary>
    /// Mint, the default, is the style's own colour; the others are set on the application's resources,
    /// which take precedence over the merged palette, so every DynamicResource picks them up at once.
    /// </summary>
    public static void ApplyAccent(AccentColor accent)
    {
        var resources = Application.Current.Resources;
        foreach (string key in AccentKeys.Concat(ManualAccentKeys.Select(k => k.Key)))
            resources.Remove(key);
        if (Accents.TryGetValue((accent, Style, IsDark), out string? colours))
        {
            foreach (var (key, colour) in AccentKeys.Zip(colours.Split(' ')))
                resources[key] = Brush(colour);
            if (Style == AppStyle.Manual)
                foreach (var (key, same) in ManualAccentKeys)
                    resources[key] = resources[same];
        }
        resources[ThemedElement.StampKey] = new object();   // What draws itself draws again.
    }

    /// <summary>The colour an accent gives to buttons and switches in the style on screen.</summary>
    public static Brush Swatch(AccentColor accent) =>
        Accents.TryGetValue((accent, Style, IsDark), out string? colours)
            ? Brush(colours.Split(' ')[1])
            : (Brush)Application.Current.Resources.MergedDictionaries[0]["Brush.AccentFill"];

    // ===== Windows' own light or dark =====

    private static bool _following;

    /// <summary>When the theme is "System", re-apply it as soon as Windows switches light/dark.</summary>
    public static void FollowSystemTheme()
    {
        if (_following) return;
        _following = true;
        _transparent = SystemTransparencyOn();

        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category != UserPreferenceCategory.General)
                return;
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (Store.Settings.Theme == AppTheme.System && SystemPrefersDark() != IsDark)
                    Apply(AppTheme.System);
                else if (SystemTransparencyOn() != _transparent)   // Any program announces settings all the time; done again for each, the windows blink.
                    foreach (Window window in Application.Current.Windows)
                        ApplyChrome(window);
                _transparent = SystemTransparencyOn();
            });
        };
    }

    private static bool _transparent;

    private static bool SystemPrefersDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    // ===== Window frame =====

    /// <summary>Rounded Win11 corners + dark/light DWM frame to match the palette.</summary>
    public static void ApplyChrome(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            window.SourceInitialized -= OnSourceInitialized;
            window.SourceInitialized += OnSourceInitialized;
            return;
        }

        int dark = IsDark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        int round = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        if (window is MainWindow)
            ApplyBackdrop(window, hwnd);
    }

    /// <summary>
    /// Mica and Acrylic need Windows 11 22H2 (build 22621) and Windows' own "Transparency effects"
    /// switch on; otherwise the windows stay solid.
    /// </summary>
    public static bool BackdropSupported =>
        Environment.OSVersion.Version.Build >= 22621 && SystemTransparencyOn();

    /// <summary>Only the manual has a plain frame to see through; the level draws its own sky, and dialogs are solid.</summary>
    public static bool BackdropActive => Style == AppStyle.Manual && Store.Settings.FrameBackdrop != WindowBackdrop.Off && BackdropSupported;

    private static void ApplyBackdrop(Window window, IntPtr hwnd)
    {
        bool on = BackdropActive;

        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
            target.BackgroundColor = on ? Colors.Transparent : Colors.Black;
        if (System.Windows.Shell.WindowChrome.GetWindowChrome(window) is { } chrome && !chrome.IsFrozen)
            chrome.GlassFrameThickness = on ? new Thickness(-1) : new Thickness(0, 0, 0, 1);
        var margins = on ? new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 } : new MARGINS { Bottom = 1 };
        DwmExtendFrameIntoClientArea(hwnd, ref margins);

        int type = !on ? DWMSBT_NONE : Store.Settings.FrameBackdrop == WindowBackdrop.Mica ? DWMSBT_MAINWINDOW : DWMSBT_TRANSIENTWINDOW;
        if (BackdropSupported)
            DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref type, sizeof(int));

        // The frame's own colour stays, thinned: the text on it has to read over any wallpaper.
        if (on && window.TryFindResource("Brush.Frame") is SolidColorBrush { Color: var c })
        {
            var veil = new SolidColorBrush(Color.FromArgb(0xCC, c.R, c.G, c.B));
            veil.Freeze();
            window.Background = veil;
        }
        else
            window.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "Brush.Frame");
    }

    private static SolidColorBrush Brush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private static bool SystemTransparencyOn()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("EnableTransparency") is not int value || value != 0;
    }

    private static void OnSourceInitialized(object? sender, EventArgs e)
    {
        if (sender is Window window)
        {
            window.SourceInitialized -= OnSourceInitialized;
            ApplyChrome(window);
            HideUntilDrawn(window);
        }
    }

    /// <summary>A window's first picture is on the screen.</summary>
    public static event Action<Window>? Drawn;

    /// <summary>
    /// Windows shows a new window before WPF has drawn anything in it: a white flash the size of the window. It stays
    /// cloaked, which is open but not on the screen, until its first picture is ready.
    /// </summary>
    private static void HideUntilDrawn(Window window)
    {
        if (window.AllowsTransparency)
            return;   // Those have nothing white to show.
        var hwnd = new WindowInteropHelper(window).Handle;
        int on = 1;
        DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref on, sizeof(int));
        bool shown = false;
        // Whatever happens to the drawing, a window can't stay out of sight.
        var limit = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        void Show()
        {
            limit.Stop();
            if (shown)
                return;
            shown = true;
            try { PaintPicture(window, hwnd); }
            catch (Exception ex) { Logger.Warn("ThemeManager::PaintPicture", ex.Message); }   // A flash, at worst.
            int off = 0;
            DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref off, sizeof(int));
            Drawn?.Invoke(window);
        }
        limit.Tick += (_, _) => Show();
        limit.Start();
        // ContentRendered says the picture was handed over; two frames later it is on the window.
        window.ContentRendered += (_, _) =>
        {
            int frames = 0;
            void Frame(object? s, EventArgs e)
            {
                if (++frames < 3)
                    return;
                CompositionTarget.Rendering -= Frame;
                Show();
            }
            CompositionTarget.Rendering += Frame;
        };
    }

    /// <summary>
    /// WPF only hands its drawing to a window that is on the screen, a moment after it gets there. Until then Windows shows
    /// what the window holds: white, or this picture of it.
    /// </summary>
    private static void PaintPicture(Window window, IntPtr hwnd)
    {
        if (window.WindowState == WindowState.Minimized || !GetClientRect(hwnd, out var size) || size.Right <= 0 || size.Bottom <= 0)
            return;
        var scale = VisualTreeHelper.GetDpi(window);
        var picture = new System.Windows.Media.Imaging.RenderTargetBitmap(size.Right, size.Bottom, scale.PixelsPerInchX, scale.PixelsPerInchY, PixelFormats.Pbgra32);
        picture.Render(window);
        var pixels = new byte[size.Right * size.Bottom * 4];
        picture.CopyPixels(pixels, size.Right * 4, 0);
        var header = new BitmapHeader { Size = 40, Width = size.Right, Height = -size.Bottom, Planes = 1, Bits = 32 };   // Minus: from the top down.
        IntPtr canvas = GetDC(hwnd);
        if (canvas == IntPtr.Zero)
            return;
        try { SetDIBitsToDevice(canvas, 0, 0, (uint)size.Right, (uint)size.Bottom, 0, 0, 0, (uint)size.Bottom, pixels, ref header, 0); }
        finally { ReleaseDC(hwnd, canvas); }
    }

    private struct Edges { public int Left, Top, Right, Bottom; }

    private struct BitmapHeader
    {
        public int Size, Width, Height;
        public short Planes, Bits;
        public int Compression, Bytes, PerMeterX, PerMeterY, Colours, Important;
    }

    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Edges edges);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr canvas);
    [DllImport("gdi32.dll")] private static extern int SetDIBitsToDevice(IntPtr canvas, int x, int y, uint width, uint height, int fromX, int fromY, uint first, uint lines, byte[] pixels, ref BitmapHeader header, uint colours);

    private const int DWMWA_CLOAK = 13;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMSBT_NONE = 1, DWMSBT_MAINWINDOW = 2, DWMSBT_TRANSIENTWINDOW = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
