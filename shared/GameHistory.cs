using System.Text.Json;
using System.Text.Json.Serialization;

namespace BloxCode.Core;

/// <summary>One visit to a game: what it was, which server, and for how long.</summary>
public sealed class PlayedGame
{
    public long PlaceId { get; set; }
    public long? UniverseId { get; set; }
    public string? JobId { get; set; }
    public string Name { get; set; } = "";
    public string? Creator { get; set; }
    public string? IconUrl { get; set; }
    public ServerKind Kind { get; set; }
    public DateTime JoinedAt { get; set; }
    public DateTime? LeftAt { get; set; }
    /// <summary>
    /// When the watcher last saw this visit going on, noted about once a minute. If the PC goes off
    /// mid-game nobody writes the leave, and the visit ends here instead of at the next start.
    /// </summary>
    public DateTime? LastSeenAt { get; set; }

    [JsonIgnore]
    public TimeSpan Played => (EndAt(DateTime.UtcNow) - JoinedAt) is { Ticks: > 0 } t ? t : TimeSpan.Zero;

    /// <summary>When the visit ended; while it goes on, <paramref name="now"/>.</summary>
    public DateTime EndAt(DateTime now) =>
        LeftAt ?? (LastSeenAt is { } seen && now.ToUniversalTime() - seen > GameHistory.SeenGrace ? seen : now);
}

public sealed record PlayStats(TimeSpan Total, int Sessions, string? TopGame, TimeSpan TopGameTime);

/// <summary>
/// The games played through Blox Code, newest first, in History.json next to State.json. The
/// background watcher (its own process) writes it while Roblox runs; the menu only reads it.
/// </summary>
public static class GameHistory
{
    public const int MaxEntries = 400;

    /// <summary>How often the watcher notes that a visit goes on, and how long without a note means nobody is watching it.</summary>
    public static readonly TimeSpan SeenEvery = TimeSpan.FromMinutes(1), SeenGrace = TimeSpan.FromMinutes(3);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    // Several Blox Code processes (menu, watcher) may touch the file; a named mutex keeps writes whole.
    private const string LockName = "BloxCode-History";

    public static string FilePath => Path.Combine(Paths.StateDir, "History.json");

    public static List<PlayedGame> Load()
    {
        try
        {
            return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : new();
        }
        catch (Exception ex)
        {
            Logger.Warn("GameHistory::Load", ex.Message);
            return new();
        }
    }

    /// <summary>
    /// The visits in a History.json. A damaged or hand-edited file can hold null entries or a
    /// missing name; those are dropped or filled in, never handed to the menu.
    /// </summary>
    private static List<PlayedGame> Parse(string json)
    {
        var list = JsonSerializer.Deserialize<List<PlayedGame?>>(json, Options) ?? new();
        var games = new List<PlayedGame>(list.Count);
        foreach (var game in list)
        {
            if (game is null)
                continue;
            if (string.IsNullOrWhiteSpace(game.Name))
                game.Name = $"Place {game.PlaceId}";   // the same fallback as a join whose name couldn't be fetched
            games.Add(game);
        }
        return games;
    }

    /// <summary>Records a join; returns the entry so the leave can close it.</summary>
    public static void Joined(GameSession session, GameInfo? game) => Update(list =>
    {
        list.Insert(0, new PlayedGame
        {
            PlaceId = session.PlaceId,
            UniverseId = game?.UniverseId ?? session.UniverseId,
            JobId = session.JobId,
            Name = game?.Name is { Length: > 0 } name ? name : $"Place {session.PlaceId}",
            Creator = game?.Creator,
            IconUrl = game?.IconUrl,
            Kind = session.Kind,
            JoinedAt = session.JoinedAt,
        });
        if (list.Count > MaxEntries)
            list.RemoveRange(MaxEntries, list.Count - MaxEntries);
    });

    public static void Left(GameSession session, DateTime? at = null) => Update(list =>
    {
        if (Open(list, session) is { } entry)
            entry.LeftAt = at ?? DateTime.UtcNow;
    });

    private static PlayedGame? Open(List<PlayedGame> list, GameSession session) =>
        list.FirstOrDefault(g => g.JobId == session.JobId && g.PlaceId == session.PlaceId && g.LeftAt is null);

    /// <summary>Notes that these visits are still going on.</summary>
    public static void Seen(IEnumerable<GameSession> sessions, DateTime at) => Update(list =>
    {
        foreach (var session in sessions)
            if (Open(list, session) is { } entry)
                entry.LastSeenAt = at;
    });

    /// <summary>
    /// Ends the visits that never got a leave: at <paramref name="at"/> when they were going on just
    /// before it (Roblox closed without a word), otherwise when they were last seen (the PC went off).
    /// </summary>
    /// <param name="onlyLost">Leave the ones that may still be going on: for when a watcher starts.</param>
    public static void CloseDangling(DateTime at, bool onlyLost = false) => Update(list =>
    {
        foreach (var entry in list.Where(g => g.LeftAt is null))
        {
            var seen = entry.LastSeenAt ?? entry.JoinedAt;
            bool lost = at - seen > SeenGrace;
            if (lost)
                entry.LeftAt = seen;
            else if (!onlyLost)
                entry.LeftAt = at > entry.JoinedAt ? at : entry.JoinedAt;
        }
    });

    public static void Forget(long placeId) => Update(list => list.RemoveAll(g => g.PlaceId == placeId));

    public static void Clear() => Update(list => list.Clear());

    /// <summary>The latest visit of each game, newest first.</summary>
    public static List<PlayedGame> Recent(int count, List<PlayedGame>? history = null) =>
        (history ?? Load()).GroupBy(g => g.PlaceId).Select(g => g.First()).Take(count).ToList();

    public static PlayStats Stats(TimeSpan window, List<PlayedGame>? history = null)
    {
        var now = DateTime.UtcNow;
        var since = now - window;
        var visits = (history ?? Load()).Where(g => g.EndAt(now) > since).ToList();
        TimeSpan Within(PlayedGame g) => g.EndAt(now) - (g.JoinedAt > since ? g.JoinedAt : since) is { Ticks: > 0 } t ? t : TimeSpan.Zero;

        var top = visits.GroupBy(g => g.PlaceId)
            .Select(g => (Name: g.First().Name, Time: g.Aggregate(TimeSpan.Zero, (sum, v) => sum + Within(v))))
            .OrderByDescending(g => g.Time)
            .FirstOrDefault();
        return new PlayStats(visits.Aggregate(TimeSpan.Zero, (sum, v) => sum + Within(v)), visits.Count, top.Name, top.Time);
    }

    /// <summary>
    /// A game name without the emoji and seasonal tags games put in their titles ("[🎃] Blox Fruits"
    /// becomes "Blox Fruits"), for places whose fonts can't draw emoji.
    /// </summary>
    public static string PlainName(string name)
    {
        var text = new System.Text.StringBuilder();
        foreach (var rune in name.EnumerateRunes())
        {
            var category = System.Text.Rune.GetUnicodeCategory(rune);
            bool symbol = rune.Value >= 0x1F000 || category is System.Globalization.UnicodeCategory.OtherSymbol
                || category is System.Globalization.UnicodeCategory.Surrogate || rune.Value is 0xFE0F or 0x200D;
            if (!symbol)
                text.Append(rune.ToString());
        }
        string plain = System.Text.RegularExpressions.Regex.Replace(text.ToString(), @"[\[\(\{]\s*[\]\)\}]", "");
        plain = System.Text.RegularExpressions.Regex.Replace(plain, @"\s{2,}", " ").Trim();
        return plain.Length > 0 ? plain : name;
    }

    /// <summary>"3h 05m", "3h", "42m", "under a minute".</summary>
    public static string Duration(TimeSpan time) =>
        time.TotalHours >= 1 ? time.Minutes == 0 ? L.F($"{(int)time.TotalHours}h") : L.F($"{(int)time.TotalHours}h {time.Minutes:00}m")
        : time.TotalMinutes >= 1 ? L.F($"{(int)time.TotalMinutes}m")
        : L.T("under a minute");

    /// <summary>"just now", "25m ago", "3h ago", "yesterday", "4 days ago".</summary>
    public static string Ago(DateTime utc)
    {
        var age = DateTime.UtcNow - utc;
        return age.TotalMinutes < 2 ? L.T("just now")
            : age.TotalHours < 1 ? L.F($"{(int)age.TotalMinutes}m ago")
            : age.TotalDays < 1 ? L.F($"{(int)age.TotalHours}h ago")
            : age.TotalDays < 2 ? L.T("yesterday")
            : L.F($"{(int)age.TotalDays} days ago");
    }

    /// <summary>
    /// The list a change is applied to. Unlike <see cref="Load"/> it never turns "couldn't read"
    /// into "empty", which would write over the whole history: a file that can't be read right now
    /// (held by an antivirus) is retried and otherwise the change is skipped, and a file that isn't
    /// valid JSON is kept as History.json.corrupt before starting over.
    /// </summary>
    private static List<PlayedGame> LoadForChange()
    {
        if (!File.Exists(FilePath))
            return new();

        string text;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                text = File.ReadAllText(FilePath);
                break;
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(200);
            }
        }

        try
        {
            return Parse(text);
        }
        catch (JsonException ex)
        {
            Logger.Warn("GameHistory::Update", $"History.json is damaged ({ex.Message}); kept as History.json.corrupt");
            File.Copy(FilePath, FilePath + ".corrupt", overwrite: true);
            return new();
        }
    }

    private static void Update(Action<List<PlayedGame>> change)
    {
        using var gate = new Mutex(false, LockName);
        bool owned = false;
        try
        {
            try { owned = gate.WaitOne(TimeSpan.FromSeconds(5)); }
            catch (AbandonedMutexException) { owned = true; }

            var list = LoadForChange();
            change(list);
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(list, Options));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Logger.Warn("GameHistory::Update", ex.Message);
        }
        finally
        {
            if (owned)
                gate.ReleaseMutex();
        }
    }
}
