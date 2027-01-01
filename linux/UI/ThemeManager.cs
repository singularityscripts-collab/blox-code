using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>
/// The interface's styles, each light or dark. The application merges three dictionaries:
/// [0] the palette (Themes/Manual|Fase|Virada.Palette.axaml), which has both light and dark, so the desktop's
/// own switch is followed by itself; [1] how controls are built, the same in both (Themes/Controls.axaml);
/// [2] the style's look: fonts, sizes, fills (Themes/Manual|Fase.axaml). Another style needs its windows
/// made again (<see cref="MainWindow.Reopen"/>). An accent colour of the user's comes as a [3].
/// Virada is the level with another palette and scenery.
/// </summary>
public static class ThemeManager
{
    public static bool IsDark => Application.Current?.ActualThemeVariant == ThemeVariant.Dark;

    /// <summary>The style on screen: the saved one, once <see cref="Apply"/> has run.</summary>
    public static AppStyle Style { get; private set; } = AppStyle.Manual;   // What App.axaml starts with.

    /// <summary>The pixel level or a dress of it: notched corners, the sky over the pages.</summary>
    public static bool IsLevel => Style != AppStyle.Manual;

    /// <summary>The level on New Year's Eve.</summary>
    public static bool IsNewYear => Style == AppStyle.Virada;

    /// <summary>Puts the saved style on screen, light or dark.</summary>
    /// <returns>True when the style changed: windows already open have to be made again.</returns>
    public static bool Apply(AppTheme theme)
    {
        var app = Application.Current!;
        app.RequestedThemeVariant = theme switch
        {
            AppTheme.Light => ThemeVariant.Light,
            AppTheme.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
        bool restyled = Style != Store.Settings.Style;
        Style = Store.Settings.Style;
        if (restyled)
        {
            var dictionaries = app.Resources.MergedDictionaries;
            dictionaries[0] = Palette(Style);
            dictionaries[2] = Load(IsLevel ? "Fase" : "Manual");
        }
        ApplyGold();
        ApplyAccent(Store.Settings.Accent);
        return restyled;
    }

    /// <summary>A style's colours, light and dark: also for drawing it while the other one is on screen.</summary>
    public static IResourceProvider Palette(AppStyle style) => Load($"{style}.Palette");

    private static ResourceInclude Load(string name) => new((Uri?)null) { Source = new Uri($"avares://BloxCode/UI/Themes/{name}.axaml") };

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
            Application.Current!.Resources["Brush.Mascot"] = new ImmutableSolidColorBrush(Color.Parse("#F2B92E"));
        else
            Application.Current!.Resources.Remove("Brush.Mascot");
    }

    // ===== Accent colours: the same values as the Windows app (windows/UI/ThemeManager.cs) =====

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

    /// <summary>Mint, the default, is the style's own colour; any other goes over the palette, in both light and dark.</summary>
    public static void ApplyAccent(AccentColor accent)
    {
        var dictionaries = Application.Current!.Resources.MergedDictionaries;
        while (dictionaries.Count > 3)
            dictionaries.RemoveAt(3);
        if (!Accents.ContainsKey((accent, Style, false)))
            return;
        var colours = new ResourceDictionary();
        foreach (bool dark in new[] { false, true })
        {
            var one = new ResourceDictionary();
            foreach (var (key, colour) in AccentKeys.Zip(Accents[(accent, Style, dark)].Split(' ')))
                one[key] = new ImmutableSolidColorBrush(Color.Parse(colour));
            if (Style == AppStyle.Manual)
                foreach (var (key, same) in ManualAccentKeys)
                    one[key] = one[same];
            colours.ThemeDictionaries[dark ? ThemeVariant.Dark : ThemeVariant.Light] = one;
        }
        dictionaries.Add(colours);
    }

    /// <summary>The colour an accent gives to buttons and switches in the style on screen.</summary>
    public static IBrush Swatch(AccentColor accent) =>
        Accents.TryGetValue((accent, Style, IsDark), out string? colours)
            ? new ImmutableSolidColorBrush(Color.Parse(colours.Split(' ')[1]))
            : Application.Current!.Resources.MergedDictionaries[0].TryGetResource("Brush.AccentFill", IsDark ? ThemeVariant.Dark : ThemeVariant.Light, out object? own) && own is IBrush brush
                ? brush
                : Brushes.Transparent;
}
