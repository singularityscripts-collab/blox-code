namespace BloxCode.Core;

/// <summary>What typing something on Home does in the New Year's Eve style.</summary>
public enum Secret { None, Fireworks, Year, LastYear, Midnight, Gold }

/// <summary>
/// The calendar and the words of the New Year's Eve style, the same on Windows and Linux. Nothing here
/// asks the internet or writes anything: it is all up to the PC's clock.
/// </summary>
public static class NewYear
{
    /// <summary>The PC's clock; the tests bring their own.</summary>
    public static Func<DateTime> Now { get; set; } = () => DateTime.Now;

    /// <summary>The year being celebrated: from July on, the one to come.</summary>
    public static int Year(DateTime now) => now.Month >= 7 ? now.Year + 1 : now.Year;

    /// <summary>How long until midnight, on the last day of the year only.</summary>
    public static TimeSpan? Left(DateTime now) =>
        now is { Month: 12, Day: 31 } ? new DateTime(now.Year + 1, 1, 1) - now : null;

    /// <summary>The first hour of the year: whoever opens the window by then still gets the show.</summary>
    public static bool JustTurned(DateTime now) => now is { Month: 1, Day: 1, Hour: 0 };

    /// <summary>What the sky of Home says: the countdown on the last day, the greeting on the first. Null on the others.</summary>
    public static string? Headline(DateTime now)
    {
        if (Left(now) is { } left)
        {
            // Rounded up, so that it says 1 until the year turns.
            var seconds = TimeSpan.FromSeconds(Math.Ceiling(left.TotalSeconds));
            string clock = $"{(int)seconds.TotalHours:00}:{seconds.Minutes:00}:{seconds.Seconds:00}";
            return L.F($"{Year(now)} in {clock}");
        }
        return now is { Month: 1, Day: 1 } ? L.F($"Happy {now.Year}!") : null;
    }

    /// <summary>In January, until the first game of the year is played. Where games aren't remembered nobody knows, and it isn't said.</summary>
    public static bool AwaitsFirstGame(DateTime now, IEnumerable<PlayedGame> history) =>
        now.Month == 1 && Store.Settings.RememberGames && history.All(g => g.JoinedAt.ToLocalTime().Year != now.Year);

    /// <summary>What each colour brings when worn on New Year's Eve, as they say in Brazil.</summary>
    public static string Brings(AccentColor colour, int year) => colour switch
    {
        AccentColor.Sky => L.F($"Blue, for a calm {year}"),
        AccentColor.Violet => L.F($"Violet, for an inspired {year}"),
        AccentColor.Rose => L.F($"Pink, for love in {year}"),
        AccentColor.Amber => L.F($"Orange, for energy in {year}"),
        _ => L.F($"Gold, for riches in {year}"),
    };

    /// <summary>The messages in the bottle.</summary>
    public static readonly string[] Wishes =
    {
        L.K("May your ping stay low the whole year."),
        L.K("May your FPS go up like these fireworks."),
        L.K("This is the year that impossible obby falls."),
        L.K("May nobody unplug the router in the middle of the match."),
        L.K("A new friend is waiting for you on the next server."),
        L.K("May every rare item drop for you."),
        L.K("Every \"game over\" is just the start of another try."),
        L.K("One block a day, and by December you have a castle."),
        L.K("May your team know what it is doing. At least once."),
        L.K("Drink some water. I would, if I weren't electronic."),
        L.K("Save some of your time for the people in the living room."),
        L.K("May updates only come while you sleep."),
    };
}

/// <summary>Listens to the keys pressed on Home for the words that do something.</summary>
public sealed class SecretWords
{
    public const char Up = '↑', Down = '↓', Left = '←', Right = '→';

    private const string Code = "↑↑↓↓←→←→ba";

    private string _typed = "";

    /// <summary>
    /// The last key went on with the code of the arrows, far enough to be no accident: it does nothing else, or the
    /// arrows would take the keyboard all over the page meanwhile.
    /// </summary>
    public bool IsInCode { get; private set; }

    /// <summary>One more key. Without spaces in any word: with a button selected, a space presses it.</summary>
    /// <param name="inBox">Typed in a text box, where words are only words. The code still counts: nobody writes with arrows.</param>
    public Secret Type(char key, DateTime now, bool inBox = false)
    {
        key = char.ToLowerInvariant(key);
        int done = Enumerable.Range(1, Code.Length).LastOrDefault(n => (_typed + key).EndsWith(Code[..n], StringComparison.Ordinal));
        IsInCode = done > 2;
        if (inBox && done == 0)
        {
            _typed = "";
            return Secret.None;
        }
        _typed += key;
        if (_typed.Length > 24)
            _typed = _typed[^24..];
        int year = NewYear.Year(now);
        var found = Is("fogos") || Is("fireworks") ? Secret.Fireworks
            : Is("uvas") || Is("grapes") ? Secret.Midnight
            : Is($"{year}") ? Secret.Year
            : Is($"{year - 1}") ? Secret.LastYear
            : Is(Code) ? Secret.Gold
            : Secret.None;
        if (found != Secret.None)
            _typed = "";
        return found;
    }

    private bool Is(string word) => _typed.EndsWith(word, StringComparison.Ordinal);
}
