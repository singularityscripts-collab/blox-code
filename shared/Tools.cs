using System.Text.Json;

namespace BloxCode.Core;

/// <summary>A game the Tools page knows about: enough to recognise it when it is joined.</summary>
public abstract class GameItem
{
    public long PlaceId { get; set; }
    public long? UniverseId { get; set; }
    /// <summary>The game's name, for the lists.</summary>
    public string Game { get; set; } = "";

    /// <summary>The same game, even in another of its places (many games are several).</summary>
    public bool IsFor(long placeId, long? universeId) => PlaceId == placeId || (UniverseId is { } mine && universeId == mine);
}

/// <summary>"Shop, every 5 minutes": says so while its game is being played.</summary>
public sealed class GameTimer : GameItem
{
    public string Name { get; set; } = "";
    public int Minutes { get; set; } = 5;
    /// <summary>Counts from midnight, so every 5 minutes is 15:00, 15:05…; otherwise from the moment the game was joined.</summary>
    public bool OnTheClock { get; set; }
    public bool On { get; set; } = true;
}

/// <summary>That a game has notes. What they say is in a text file of their own (see <see cref="GameNotes"/>).</summary>
public sealed class GameNote : GameItem
{
    /// <summary>Shows by itself, over the game, when the game is joined.</summary>
    public bool OpenOnJoin { get; set; }
}

/// <summary>A game to hear about when its makers change it.</summary>
public sealed class WatchedGame : GameItem
{
    /// <summary>When Roblox says it last changed.</summary>
    public DateTime? Updated { get; set; }
    /// <summary>The change already told about.</summary>
    public DateTime? Told { get; set; }
}

/// <summary>Windows: a window kept over the game (see FixedWindows).</summary>
public sealed class FixedWindow
{
    public long Handle { get; set; }
    public int Pid { get; set; }
    public string Title { get; set; } = "";
    public int Opacity { get; set; } = 100;
    /// <summary>It already kept itself over the others: it stays so when it is let go.</summary>
    public bool WasOnTop { get; set; }
    /// <summary>It wasn't see-through before, so that goes when it is let go.</summary>
    public bool AddedLayer { get; set; }
}

public enum BarCorner { TopLeft, TopRight, BottomLeft, BottomRight }

/// <summary>Windows: the small bar over the game.</summary>
public sealed class BarOptions
{
    public bool On { get; set; }
    [System.Text.Json.Serialization.JsonConverter(typeof(KnownOrDefault<BarCorner>))]
    public BarCorner Corner { get; set; } = BarCorner.BottomLeft;
    public bool Clock { get; set; } = true;
    public bool Session { get; set; } = true;
    public bool Cpu { get; set; } = true;
    public bool Memory { get; set; } = true;
    public bool Battery { get; set; } = true;
}

public sealed class ToolsData
{
    /// <summary>Explain a lost connection, and offer the way back.</summary>
    public bool ExplainDrops { get; set; } = true;
    /// <summary>Say when the server is far and a nearer one would answer much faster.</summary>
    public bool WarnFarServer { get; set; } = true;
    public bool TimerSound { get; set; } = true;
    public List<GameTimer> Timers { get; set; } = new();
    public List<GameNote> Notes { get; set; } = new();
    public List<WatchedGame> Watched { get; set; } = new();
    public DateTime? WatchedCheckedAt { get; set; }
    public BarOptions Bar { get; set; } = new();
    public List<FixedWindow> FixedWindows { get; set; } = new();
    /// <summary>Windows: Roblox's volume in the mixer, 0–100; null leaves it alone.</summary>
    public int? RobloxVolume { get; set; }
    /// <summary>Windows: no sound from Roblox while another window is in front.</summary>
    public bool MuteInBackground { get; set; }
    /// <summary>Roblox is muted by us right now. Windows remembers it, so it has to be undone even after a crash.</summary>
    public bool MutedNow { get; set; }
}

/// <summary>
/// What the Tools page keeps, in Tools.json next to Settings.json. A file of its own because the page
/// changes it while the process that watches Roblox reads it: what is set there works in the game
/// that is already open.
/// </summary>
public static class Tools
{
    public const int MaxMinutes = 24 * 60, MaxName = 60;
    private const string LockName = "BloxCode-Tools";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly object Sync = new();
    private static ToolsData _current = new();
    private static (string Path, DateTime Written) _read;

    public static string FilePath => Path.Combine(Paths.Config, "Tools.json");

    /// <summary>As the file is now; read again only when it changed. Not to be modified: see <see cref="Update"/>.</summary>
    public static ToolsData Current
    {
        get
        {
            lock (Sync)
            {
                var written = File.GetLastWriteTimeUtc(FilePath);
                if (_read == (FilePath, written))
                    return _current;
                try
                {
                    // Asked every second or two: if it is held now, the next time will do.
                    _current = File.Exists(FilePath) ? Parse(SafeFile.ReadText(FilePath, attempts: 1)) : new();
                    _read = (FilePath, written);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    Logger.Warn("Tools::Current", ex.Message);
                    if (ex is JsonException)
                    {
                        _current = new();
                        _read = (FilePath, written);
                    }
                }
                return _current;
            }
        }
    }

    /// <summary>Something on that only looks at Roblox's windows and sound.</summary>
    public static bool WorksWithoutLog => Current is var data && (data.Bar.On || data.RobloxVolume is not null || data.MuteInBackground || data.MutedNow);

    /// <summary>Something here only works with Blox Code watching the game.</summary>
    public static bool NeedsWatcher
    {
        get
        {
            var data = Current;
            return data.ExplainDrops || data.WarnFarServer || data.Timers.Any(t => t.On) || data.Notes.Any(n => n.OpenOnJoin)
                || data.Bar.On || data.RobloxVolume is not null || data.MuteInBackground || data.MutedNow;
        }
    }

    /// <summary>The file's contents, without what a damaged or hand-edited one can hold.</summary>
    public static ToolsData Parse(string json)
    {
        var data = JsonSerializer.Deserialize<ToolsData>(json, Options) ?? new();
        data.Timers = (data.Timers ?? new()).Where(t => t is { PlaceId: > 0, Minutes: > 0 and <= MaxMinutes }).ToList();
        data.Notes = (data.Notes ?? new()).Where(n => n is { PlaceId: > 0 }).GroupBy(n => n.PlaceId).Select(g => g.First()).ToList();
        data.Watched = (data.Watched ?? new()).Where(w => w is { PlaceId: > 0 }).GroupBy(w => w.PlaceId).Select(g => g.First()).ToList();
        data.FixedWindows = (data.FixedWindows ?? new()).Where(w => w is { Title: not null }).ToList();
        data.Bar ??= new();
        data.RobloxVolume = data.RobloxVolume is { } volume ? Math.Clamp(volume, 0, 100) : null;
        foreach (var timer in data.Timers)
            timer.Name ??= "";
        foreach (var item in data.Timers.Cast<GameItem>().Concat(data.Notes).Concat(data.Watched))
            if (string.IsNullOrWhiteSpace(item.Game))
                item.Game = $"Place {item.PlaceId}";
        return data;
    }

    /// <summary>For a backup: without what belongs to this PC and to the game that is open.</summary>
    internal static string ToPortableJson()
    {
        var data = Parse(JsonSerializer.Serialize(Current, Options));
        (data.FixedWindows, data.RobloxVolume, data.MuteInBackground, data.MutedNow) = (new(), null, false, false);
        return JsonSerializer.Serialize(data, Options);
    }

    /// <summary>Adds what a backup brings to what is here: its options count, and nothing of this PC goes away.</summary>
    internal static bool Merge(ToolsData saved) => Update(data =>
    {
        (data.ExplainDrops, data.WarnFarServer, data.TimerSound, data.Bar) = (saved.ExplainDrops, saved.WarnFarServer, saved.TimerSound, saved.Bar);
        data.Timers = saved.Timers.Concat(data.Timers).DistinctBy(t => (t.PlaceId, t.Name, t.Minutes, t.OnTheClock)).ToList();
        data.Notes = saved.Notes.Concat(data.Notes).DistinctBy(n => n.PlaceId).ToList();
        data.Watched = saved.Watched.Concat(data.Watched).DistinctBy(w => w.PlaceId).ToList();
    });

    /// <summary>
    /// Timers and notes made from a pinned game, or by an older version, know only one place of their game. This finds
    /// out which game it is, from the games played or from Roblox, so that they count in all its places. For
    /// the process that watches the game, once, when it starts.
    /// </summary>
    public static async Task LearnGamesAsync(HttpClient http, CancellationToken ct)
    {
        static IEnumerable<GameItem> Unknown(ToolsData data) => data.Timers.Cast<GameItem>().Concat(data.Notes).Concat(data.Watched).Where(i => i.UniverseId is null);
        try
        {
            var places = Unknown(Current).Select(i => i.PlaceId).Distinct().ToList();
            if (places.Count == 0)
                return;
            var played = GameHistory.Universes(GameHistory.LoadAll());
            var found = new Dictionary<long, long>();
            foreach (long place in places)
            {
                long? universe = played.TryGetValue(place, out long known) ? known
                    : Store.Settings.PinnedGames.FirstOrDefault(p => p.PlaceId == place)?.UniverseId ?? (await RobloxGames.GetAsync(http, place, null, ct))?.UniverseId;
                if (universe is { } game)
                    found[place] = game;
            }
            if (found.Count > 0)
                Update(data =>
                {
                    foreach (var item in Unknown(data).ToList())
                        if (found.TryGetValue(item.PlaceId, out long universe))
                            item.UniverseId = universe;
                });
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Changes the file as it is now, whoever wrote it last. False when it couldn't be read or written.</summary>
    public static bool Update(Action<ToolsData> change)
    {
        using var gate = Store.CrossProcessLock(LockName, seconds: 5);
        try
        {
            ToolsData data;
            try { data = File.Exists(FilePath) ? Parse(SafeFile.ReadText(FilePath)) : new(); }
            catch (JsonException ex)
            {
                // Kept for the user instead of written over.
                Logger.Warn("Tools::Update", ex.Message);
                File.Copy(FilePath, FilePath + ".corrupt", overwrite: true);
                data = new();
            }
            change(data);
            SafeFile.WriteText(FilePath, JsonSerializer.Serialize(data, Options));
            lock (Sync)
                _read = default;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn("Tools::Update", ex.Message);
            return false;
        }
    }
}

/// <summary>Knows when each timer of the games being played is due. Asked every couple of seconds.</summary>
public sealed class TimerClock
{
    private readonly Dictionary<string, long> _steps = new();

    /// <summary>The timers that came due since the last call. The first time it hears of one, it only starts counting.</summary>
    public List<GameTimer> Due(IEnumerable<GameTimer> timers, IReadOnlyCollection<GameSession> playing, DateTime now)
    {
        var due = new List<GameTimer>();
        var steps = new Dictionary<string, long>();
        foreach (var timer in timers)
            if (timer.On && playing.FirstOrDefault(s => timer.IsFor(s.PlaceId, s.UniverseId)) is { } session)
            {
                string key = $"{timer.PlaceId}/{timer.Name}/{timer.Minutes}/{timer.OnTheClock}/{(timer.OnTheClock ? "" : session.JobId)}";
                long step = Step(timer, session.JoinedAt, now);
                // The PC may have slept through several: said once.
                if (_steps.TryGetValue(key, out long last) && step > last && !steps.ContainsKey(key))
                    due.Add(timer);
                steps[key] = step;
            }
        _steps.Clear();
        foreach (var (key, step) in steps)
            _steps[key] = step;
        return due;
    }

    private static long Step(GameTimer timer, DateTime joinedAt, DateTime now) =>
        (long)Math.Floor((now.ToUniversalTime() - Start(timer, joinedAt, now)).TotalMinutes / timer.Minutes) + (timer.OnTheClock ? now.ToLocalTime().Date.Ticks / TimeSpan.TicksPerDay * MostSteps : 0);

    private const long MostSteps = Tools.MaxMinutes + 1;   // In a day, so the steps keep going up past midnight.

    private static DateTime Start(GameTimer timer, DateTime joinedAt, DateTime now) =>
        timer.OnTheClock ? now.ToLocalTime().Date.ToUniversalTime() : joinedAt.ToUniversalTime();

    /// <summary>When a timer on the clock comes next, in local time.</summary>
    public static DateTime NextOnTheClock(int minutes, DateTime now)
    {
        var local = now.ToLocalTime();
        var next = local.Date.AddMinutes((Math.Floor((local - local.Date).TotalMinutes / minutes) + 1) * minutes);
        return next.Date > local.Date ? local.Date.AddDays(1) : next;
    }
}

/// <summary>The notes of each game: plain text files, on this PC only.</summary>
public static class GameNotes
{
    public const int MaxLength = 100_000;

    public static string Folder => Path.Combine(Paths.Base, "Notes");

    private static string PathOf(long placeId) => Path.Combine(Folder, placeId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".txt");

    /// <summary>What it says, and when it was written; empty when there is none yet.</summary>
    /// <exception cref="IOException">It is there and couldn't be read: it must not be taken for empty and written over.</exception>
    public static (string Text, DateTime Written) Read(long placeId)
    {
        string path = PathOf(placeId);
        if (!File.Exists(path))
            return ("", default);
        var written = File.GetLastWriteTimeUtc(path);
        return (SafeFile.ReadText(path), written);
    }

    public static DateTime WrittenAt(long placeId) => File.Exists(PathOf(placeId)) ? File.GetLastWriteTimeUtc(PathOf(placeId)) : default;

    /// <summary>Saves the text; returns when it was written, to notice another window's changes.</summary>
    public static DateTime Write(long placeId, string text)
    {
        string path = PathOf(placeId);
        SafeFile.WriteText(path, text);
        return File.GetLastWriteTimeUtc(path);
    }

    public static void Delete(long placeId) => File.Delete(PathOf(placeId));

    /// <summary>There is something written, even if it can't be read right now.</summary>
    public static bool HasText(long placeId) => new FileInfo(PathOf(placeId)) is { Exists: true, Length: > 0 };

    /// <summary>Its first line with something in it, for the list.</summary>
    public static string FirstLine(long placeId)
    {
        try
        {
            return File.Exists(PathOf(placeId)) ? File.ReadLines(PathOf(placeId)).Take(50).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "" : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }
}
