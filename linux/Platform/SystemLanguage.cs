using System.Globalization;
using BloxCode.Core;

namespace BloxCode.Linux.Platform;

/// <summary>
/// The desktop's language. The app runs without ICU (InvariantGlobalization), so .NET knows no
/// culture at all: the language comes from the same variables gettext reads, and the few things of
/// Portuguese the interface needs (decimal comma, month and day names) are set here.
/// </summary>
public static class SystemLanguage
{
    public static void Use(AppLanguage language)
    {
        L.Use(language != AppLanguage.System ? language
            : IsPortuguese(Environment.GetEnvironmentVariable) ? AppLanguage.Portuguese : AppLanguage.English);
        var culture = L.IsPortuguese ? Portuguese() : CultureInfo.InvariantCulture;
        Current.NumberFormat = (NumberFormatInfo)culture.NumberFormat.Clone();
        Current.DateTimeFormat = (DateTimeFormatInfo)culture.DateTimeFormat.Clone();
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = Current;
    }

    /// <summary>
    /// One culture for good, whose formats change with the language: a culture set while a click is handled
    /// is gone when the click ends, and the pages opened later would still have the days of the old language.
    /// </summary>
    private static readonly CultureInfo Current = (CultureInfo)CultureInfo.InvariantCulture.Clone();

    /// <summary>LANGUAGE is a list by preference, and only counts when the locale isn't plain C.</summary>
    internal static bool IsPortuguese(Func<string, string?> variable)
    {
        string locale = new[] { "LC_ALL", "LC_MESSAGES", "LANG" }.Select(variable).FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? "";
        if (locale.Length == 0 || locale is "C" or "POSIX" || locale.StartsWith("C.", StringComparison.Ordinal))
            return false;
        string first = (variable("LANGUAGE") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? locale;
        return first == "pt" || first.StartsWith("pt_", StringComparison.OrdinalIgnoreCase) || first.StartsWith("pt.", StringComparison.OrdinalIgnoreCase);
    }

    private static CultureInfo Portuguese()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        (culture.NumberFormat.NumberDecimalSeparator, culture.NumberFormat.NumberGroupSeparator) = (",", ".");
        (culture.NumberFormat.PercentDecimalSeparator, culture.NumberFormat.PercentGroupSeparator) = (",", ".");
        var dates = culture.DateTimeFormat;
        string[] months = { "janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro", "dezembro", "" };
        string[] days = { "domingo", "segunda-feira", "terça-feira", "quarta-feira", "quinta-feira", "sexta-feira", "sábado" };
        string[] shortMonths = months.Select(m => m.Length > 3 ? m[..3] : m).ToArray(), shortDays = days.Select(d => d[..3]).ToArray();
        (dates.MonthNames, dates.MonthGenitiveNames) = (months, months);
        (dates.AbbreviatedMonthNames, dates.AbbreviatedMonthGenitiveNames) = (shortMonths, shortMonths);
        (dates.DayNames, dates.AbbreviatedDayNames) = (days, shortDays);
        (dates.ShortDatePattern, dates.ShortTimePattern, dates.LongTimePattern) = ("dd/MM/yyyy", "HH:mm", "HH:mm:ss");
        return culture;
    }
}
