using System.Globalization;
using System.Text.Json;

namespace BloxCode.Core;

public enum AppLanguage { System, English, Portuguese }

/// <summary>
/// The interface's language. The English text in the code is the key, and Languages\pt.json holds
/// its Portuguese; a text missing there shows in English, so a new sentence never breaks anything.
/// Until <see cref="Use"/> is called, everything is English.
/// </summary>
public static class L
{
    private static Dictionary<string, string>? _texts;

    public static bool IsPortuguese => _texts is not null;

    public static void Use(AppLanguage language)
    {
        bool portuguese = language == AppLanguage.Portuguese
            || (language == AppLanguage.System && CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "pt")
            || (language == AppLanguage.System && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pt");
        _texts = portuguese ? Portuguese() : null;
    }

    /// <summary>The Portuguese texts by their English.</summary>
    public static Dictionary<string, string> Portuguese()
    {
        try
        {
            using var stream = typeof(L).Assembly.GetManifestResourceStream("pt.json");
            return stream is null ? new() : JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new();
        }
        catch (JsonException ex)
        {
            Logger.Error("L::Portuguese", ex);
            return new();
        }
    }

    /// <summary>A fixed text.</summary>
    public static string T(string english) => Find(english) ?? english;

    /// <summary>Marks a text kept in a static table: it stays English there, and is translated where it is shown.</summary>
    public static string K(string english) => english;

    /// <summary>A text with values in it: the key has {0}, {1}… where they go.</summary>
    public static string F(FormattableString text)
    {
        if (Find(text.Format) is { } translated)
        {
            try { return string.Format(CultureInfo.CurrentCulture, translated, text.GetArguments()); }
            catch (FormatException) { }   // A slip in the translation: the English still reads.
        }
        return text.ToString(CultureInfo.CurrentCulture);
    }

    /// <summary>The translation, or null when there is none (or the interface is in English).</summary>
    public static string? Find(string english) =>
        _texts is { } texts && texts.TryGetValue(english, out var text) ? text : null;
}
