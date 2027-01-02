using System.Globalization;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>Days as the interface's language writes them: Windows may be in another one.</summary>
internal static class Dates
{
    /// <summary>The PC's own way when it speaks the same language (a British one writes dates its way).</summary>
    private static CultureInfo Culture
    {
        get
        {
            string language = L.IsPortuguese ? "pt" : "en";
            return CultureInfo.CurrentCulture.TwoLetterISOLanguageName == language ? CultureInfo.CurrentCulture
                : CultureInfo.GetCultureInfo(L.IsPortuguese ? "pt-BR" : "en-US");
        }
    }

    /// <summary>"Thu"</summary>
    public static string Weekday(DateTime day) => day.ToString("ddd", Culture).TrimEnd('.');

    /// <summary>"31 Dec"</summary>
    public static string Short(DateTime day) => day.ToString("d MMM", Culture);

    /// <summary>"31/12/2026 15:40"</summary>
    public static string Moment(DateTime at) => at.ToString("g", Culture);

    /// <summary>"Thursday, 31 December", to be heard.</summary>
    public static string Long(DateTime day) => day.ToString(L.IsPortuguese ? "dddd, d 'de' MMMM" : "dddd, d MMMM", Culture);
}
