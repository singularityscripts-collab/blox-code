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
    /// <summary>Taken off the recent games by hand. The time played still counts, and playing it again brings the game back.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hidden { get; set; }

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
/// The older visits move to a file of their own, which only the statistics and the backup read:
/// History.json is written every minute of a game, so it has to stay small.
/// </summary>
public static class GameHistory
{
    public const int MaxEntries = 400;
    /// <summary>How many leave at a time, so that the older ones aren't written again on every join.</summary>
    private const int MovedAtOnce = 100;

    /// <summary>How often the watcher notes that a visit goes on, and how long without a note means nobody is watching it.</summary>
    public static readonly TimeSpan SeenEvery = TimeSpan.FromMinutes(1), SeenGrace = TimeSpan.FromMinutes(3);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };
    private static readonly JsonSerializerOptions Compact = new(Options) { WriteIndented = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    // Several Blox Code processes (menu, watcher) may touch the file; a named mutex keeps writes whole.
    private const string LockName = "BloxCode-History";

    public static string FilePath => Path.Combine(Paths.StateDir, "History.json");
    public static string OlderPath => Path.Combine(Paths.StateDir, "History.older.json");

    /// <summary>The last visits: what Home needs.</summary>
    public static List<PlayedGame> Load() => Load(FilePath);

    /// <summary>Every visit, for the statistics.</summary>
    public static List<PlayedGame> LoadAll()
    {
        // In this order one that moves meanwhile is seen twice, not missed.
        var recent = Load();
        return Join(recent, Load(OlderPath));
    }

    private static List<PlayedGame> Load(string path)
    {
        try
        {
            return File.Exists(path) ? Parse(SafeFile.ReadText(path)) : new();
        }
        catch (Exception ex)
        {
            Logger.Warn("GameHistory::Load", ex.Message);
            return new();
        }
    }

    /// <summary>Both lists as one, newest first; a visit that is in both counts once.</summary>
    private static List<PlayedGame> Join(IEnumerable<PlayedGame> first, IEnumerable<PlayedGame> second) =>
        first.Concat(second).DistinctBy(g => (g.PlaceId, g.JoinedAt.ToUniversalTime())).OrderByDescending(g => g.JoinedAt.ToUniversalTime()).ToList();

    /// <summary>
    /// The visits in a History.json. A damaged or hand-edited file can hold null entries or a
    /// missing name; those are dropped or filled in, never handed to the menu.
    /// </summary>
    internal static List<PlayedGame> Parse(string json)
    {
        var list = JsonSerializer.Deserialize<List<PlayedGame?>>(json, Options) ?? new();
        var games = new List<PlayedGame>(list.Count);
        foreach (var game in list)
        {
            if (game is null)
                continue;
            if (string.IsNullOrWhiteSpace(game.Name))
                game.Name = Unnamed(game.PlaceId);
            games.Add(game);
        }
        return games;
    }

    /// <summary>What a visit is called until (or unless) Roblox says the game's name.</summary>
    private static string Unnamed(long placeId) => $"Place {placeId}";

    /// <summary>Records a join. Without <paramref name="game"/>, it is called what it was the last time; see <see cref="Named"/>.</summary>
    public static void Joined(GameSession session, GameInfo? game) => Update(list =>
    {
        if (list.Any(g => g.PlaceId == session.PlaceId && g.JobId == session.JobId && g.JoinedAt.ToUniversalTime() == session.JoinedAt.ToUniversalTime()))
            return;   // Its log was read again from the start.
        var known = game is null ? list.FirstOrDefault(g => g.PlaceId == session.PlaceId && g.Name != Unnamed(g.PlaceId)) : null;
        list.Insert(0, new PlayedGame
        {
            PlaceId = session.PlaceId,
            UniverseId = game?.UniverseId ?? session.UniverseId ?? known?.UniverseId,
            JobId = session.JobId,
            Name = (game?.Name ?? known?.Name) is { Length: > 0 } name ? name : Unnamed(session.PlaceId),
            Creator = game?.Creator ?? known?.Creator,
            IconUrl = game?.IconUrl ?? known?.IconUrl,
            Kind = session.Kind,
            JoinedAt = session.JoinedAt,
        });
        if (list.Count > MaxEntries)
            MoveOlder(list, MaxEntries - MovedAtOnce);
    });

    /// <summary>
    /// The game's name and picture, which come from the internet after the join was recorded: for this
    /// visit, which may be over by now, and for the earlier ones whose name never came.
    /// </summary>
    public static void Named(GameSession session, GameInfo game)
    {
        if (game.Name is not { Length: > 0 })
            return;
        Update(list =>
        {
            foreach (var entry in list.Where(g => g.PlaceId == session.PlaceId && (g.JobId == session.JobId || g.Name == Unnamed(g.PlaceId))))
                (entry.UniverseId, entry.Name, entry.Creator, entry.IconUrl) = (game.UniverseId, game.Name, game.Creator, game.IconUrl ?? entry.IconUrl);
        });
    }

    /// <summary>
    /// Leaves the first <paramref name="keep"/> in the list. The others are in their file before they
    /// leave this one: cut short in between, they are in both, and count once.
    /// </summary>
    private static void MoveOlder(List<PlayedGame> list, int keep)
    {
        var older = list.Skip(keep).ToList();
        foreach (var game in older)
            game.LeftAt ??= game.LastSeenAt ?? game.JoinedAt;
        try
        {
            WriteOlder(Join(older, LoadForChange(OlderPath)));
            list.RemoveRange(keep, list.Count - keep);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn("GameHistory::MoveOlder", ex.Message);   // They stay here until the next time.
        }
    }

    private static void WriteOlder(List<PlayedGame> list) => SafeFile.WriteText(OlderPath, JsonSerializer.Serialize(list, Compact));

    /// <summary>Adds the visits of a backup to the ones here.</summary>
    /// <returns>How many weren't here yet.</returns>
    public static int Merge(IReadOnlyCollection<PlayedGame> visits)
    {
        int added = 0;
        foreach (var game in visits)
            game.LeftAt ??= game.LastSeenAt ?? game.JoinedAt;   // Whatever was going on then isn't now.
        Update(list =>
        {
            int before = Join(list, LoadForChange(OlderPath)).Count;
            var all = Join(list, visits);
            list.Clear();
            list.AddRange(all);
            if (list.Count > MaxEntries)
                MoveOlder(list, MaxEntries - MovedAtOnce);
            added = Join(list, LoadForChange(OlderPath)).Count - before;
        });
        return added;
    }

    internal static string ToJson(List<PlayedGame> list) => JsonSerializer.Serialize(list, Compact);

    public static void Left(GameSession session, DateTime? at = null) => Update(list =>
    {
        if (Open(list, session) is not { } entry)
            return;
        var end = at ?? DateTime.UtcNow;
        entry.LeftAt = SleptSince(entry, end) ?? end;
    });

    /// <summary>When this visit was last noted, if that is longer ago than the watcher ever takes: the PC slept in between.</summary>
    private static DateTime? SleptSince(PlayedGame entry, DateTime now) => entry.LastSeenAt is { } seen && now - seen > SeenGrace ? seen : null;

    private static PlayedGame? Open(List<PlayedGame> list, GameSession session) =>
        list.FirstOrDefault(g => g.JobId == session.JobId && g.PlaceId == session.PlaceId && g.LeftAt is null);

    /// <summary>Notes that these visits are still going on. After the PC slept, what comes next is a visit of its own: the sleep isn't play time.</summary>
    public static void Seen(IEnumerable<GameSession> sessions, DateTime at) => Update(list =>
    {
        foreach (var session in sessions)
        {
            if (Open(list, session) is not { } entry)
                continue;
            if (SleptSince(entry, at) is { } slept)
            {
                entry.LeftAt = slept;
                entry = new PlayedGame
                {
                    PlaceId = entry.PlaceId, UniverseId = entry.UniverseId, JobId = entry.JobId, Name = entry.Name, Creator = entry.Creator,
                    IconUrl = entry.IconUrl, Kind = entry.Kind, Hidden = entry.Hidden, JoinedAt = at,
                };
                list.Insert(0, entry);
            }
            entry.LastSeenAt = at;
        }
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

    /// <summary>Takes a game off the recent ones until it is played again; the statistics keep its visits.</summary>
    public static void HideFromRecent(long placeId) => Update(list =>
    {
        foreach (var game in list.Where(g => g.PlaceId == placeId))
            game.Hidden = true;
    });

    public static void Clear() => Update(list =>
    {
        list.Clear();
        File.Delete(OlderPath);
    });

    /// <summary>The latest visit of each game, newest first, without the ones taken off by hand.</summary>
    public static List<PlayedGame> Recent(int count, List<PlayedGame>? history = null) =>
        (history ?? Load()).GroupBy(g => g.PlaceId).Select(g => g.First()).Where(g => !g.Hidden).Take(count).ToList();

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
    private static List<PlayedGame> LoadForChange(string path)
    {
        if (!File.Exists(path))
            return new();

        string text = SafeFile.ReadText(path);
        try
        {
            return Parse(text);
        }
        catch (JsonException ex)
        {
            Logger.Warn("GameHistory::Update", $"{Path.GetFileName(path)} is damaged ({ex.Message}); kept as {Path.GetFileName(path)}.corrupt");
            File.Copy(path, path + ".corrupt", overwrite: true);
            return new();
        }
    }

    private static void Update(Action<List<PlayedGame>> change)
    {
        using var gate = Store.CrossProcessLock(LockName, seconds: 5);
        try
        {
            var list = LoadForChange(FilePath);
            change(list);
            SafeFile.WriteText(FilePath, JsonSerializer.Serialize(list, Options));
        }
        catch (Exception ex)
        {
            Logger.Warn("GameHistory::Update", ex.Message);
        }
    }
}
