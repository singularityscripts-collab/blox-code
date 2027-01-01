using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BloxCode.Core;

public enum ServerKind { Public, Private, Reserved }

/// <summary>The game Roblox is connected to, as read from its log.</summary>
public sealed record GameSession(long PlaceId, string JobId, string Address, ServerKind Kind, long? UniverseId, DateTime JoinedAt);

/// <summary>
/// Follows the lines Roblox writes to its log and works out when a game is joined and left. The
/// lines it looks for are the ones Bloxstrap's activity watcher reads (FLog::Output, FLog::Network,
/// FLog::GameJoinUtil and FLog::SingleSurfaceApp), checked against real logs.
/// </summary>
public sealed partial class ActivityParser
{
    private long _placeId;
    private string _jobId = "";
    private string _address = "";
    private long? _universeId;
    private ServerKind _kind = ServerKind.Public;
    private bool _joining;

    public GameSession? Current { get; private set; }

    /// <summary>A game finished loading: the server is known and the player is in.</summary>
    public event Action<GameSession>? Joined;

    /// <summary>The player left the game, was disconnected or is teleporting elsewhere.</summary>
    public event Action<GameSession>? Left;

    /// <summary>The game was lost, not left: the session and Roblox's code for it. Once per session, before or after its <see cref="Left"/>.</summary>
    public event Action<GameSession, int>? Dropped;
    private GameSession? _last;   // The session a reason can still be about.

    // 2026-11-09T20:03:57.727Z,348.727173,1b98,6 [FLog::Output] ! Joining game '<job>' place 2753915549 at 1.2.3.4
    [GeneratedRegex(@"! Joining game '([0-9a-f\-]{36})' place ([0-9]+) at ([0-9\.]+)")]
    private static partial Regex JoiningRegex();

    // [FLog::Network] UDMUX Address = 1.2.3.4, Port = 53260 | RCC Server Address = 10.0.0.1, Port = 53260
    [GeneratedRegex(@"UDMUX Address = ([0-9\.]+), Port = [0-9]+")]
    private static partial Regex UdmuxRegex();

    // [FLog::Network] serverId: 1.2.3.4|53260
    [GeneratedRegex(@"\[FLog::Network\] serverId: ([0-9\.]+)\|[0-9]+")]
    private static partial Regex JoinedRegex();

    // [FLog::GameJoinLoadTime] Report game_join_loadtime: placeid:2753915549, join_time:1.29, universeid:994732206, …
    [GeneratedRegex(@"game_join_loadtime: placeid:([0-9]+),.*?universeid:([0-9]+)")]
    private static partial Regex UniverseRegex();

    // [FLog::Network] Disconnect reason received: 277 (also "Sending disconnect with reason" and "Disconnection Notification. Reason").
    // The channel has to come first: what a game prints goes through FLog::Output, and could say anything.
    [GeneratedRegex(@"^[^\[]*\[D?FLog::(?!Output)\w+\].*?(?:Disconnect reason received|Sending disconnect with reason|Disconnection Notification\. Reason)\s*:\s*([0-9]{1,5})\b")]
    private static partial Regex ReasonRegex();

    // [FLog::Network] Connection lost: …
    [GeneratedRegex(@"^[^\[]*\[D?FLog::Network\w*\] Connection lost\b")]
    private static partial Regex LostRegex();

    private void NoteDrop(string line)
    {
        if (_last is not { } session || !line.Contains("isconnect", StringComparison.Ordinal) && !line.Contains("Connection lost", StringComparison.Ordinal))
            return;
        int code = ReasonRegex().Match(line) is { Success: true } reason ? int.Parse(reason.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)
            : Current is not null && LostRegex().IsMatch(line) ? Disconnects.ConnectionLost : -1;
        if (code < 0)
            return;
        _last = null;   // Said once. After leaving on purpose, whatever comes next is no drop either.
        if (!Disconnects.IsNormal(code))
            Dropped?.Invoke(session, code);
    }

    public void Feed(string line)
    {
        NoteDrop(line);
        // Numbers too big for a long can't be a real place or universe: such a line is ignored.
        if (line.Contains("! Joining game", StringComparison.Ordinal) && JoiningRegex().Match(line) is { Success: true } joining
            && long.TryParse(joining.Groups[2].Value, out long placeId))
        {
            // A new join (first game, or the far side of a teleport) closes whatever came before.
            LeaveCurrent();
            _last = null;
            _jobId = joining.Groups[1].Value;
            _placeId = placeId;
            _address = joining.Groups[3].Value;
            _universeId = null;
            _joining = true;
            return;
        }

        if (!_joining)
        {
            if (Current is not null && IsLeaving(line))
                LeaveCurrent();
            else if (line.Contains("GameJoinUtil::joinGamePostPrivateServer", StringComparison.Ordinal))
                _kind = ServerKind.Private;
            else if (line.Contains("GameJoinUtil::initiateTeleportToReservedServer", StringComparison.Ordinal))
                _kind = ServerKind.Reserved;
            // A private server that was full or refused never says "! Joining game": the next, public one isn't private.
            else if (line.Contains("GameJoinUtil::joinGamePostStandard", StringComparison.Ordinal)
                     || line.Contains("GameJoinUtil::initiateTeleportToPlace", StringComparison.Ordinal))
                _kind = ServerKind.Public;
            return;
        }

        if (line.Contains("game_join_loadtime", StringComparison.Ordinal) && UniverseRegex().Match(line) is { Success: true } universe
            && long.TryParse(universe.Groups[1].Value, out long loadedPlace) && loadedPlace == _placeId
            && long.TryParse(universe.Groups[2].Value, out long universeId))
        {
            _universeId = universeId;
        }
        else if (line.Contains("UDMUX Address", StringComparison.Ordinal) && UdmuxRegex().Match(line) is { Success: true } udmux)
        {
            // Behind Roblox's proxy the "at" address is internal; the UDMUX one is what players connect to.
            _address = udmux.Groups[1].Value;
        }
        else if (line.Contains("serverId:", StringComparison.Ordinal) && JoinedRegex().IsMatch(line))
        {
            _joining = false;
            Current = new GameSession(_placeId, _jobId, _address, _kind, _universeId, WhenOf(line) ?? DateTime.UtcNow);
            _kind = ServerKind.Public;
            _last = Current;
            Joined?.Invoke(Current);
        }
        else if (IsLeaving(line))
        {
            // Gave up before the server answered.
            _joining = false;
            _kind = ServerKind.Public;
        }
    }

    /// <summary>
    /// The moment the line was written: a watcher that starts in the middle of a game reads about the
    /// join later than it happened. Null when it says nothing a session open now could have.
    /// </summary>
    private static DateTime? WhenOf(string line)
    {
        int end = line.IndexOf(',');
        return end > 0 && DateTime.TryParse(line.AsSpan(0, end), System.Globalization.CultureInfo.InvariantCulture,
                   System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var when)
               && DateTime.UtcNow - when is { Ticks: >= 0, TotalHours: < 24 } ? when : null;
    }

    private static bool IsLeaving(string line) =>
        line.Contains("[FLog::Network] Time to disconnect replication data", StringComparison.Ordinal)
        || line.Contains("[FLog::SingleSurfaceApp] initiateTeleport", StringComparison.Ordinal)
        || line.Contains("[FLog::SingleSurfaceApp] leaveUGCGameInternal", StringComparison.Ordinal);

    private void LeaveCurrent()
    {
        if (Current is not { } left)
            return;
        Current = null;
        Left?.Invoke(left);
    }
}

/// <summary>Finds the log of the Roblox player started at a given moment and hands each new line to a parser.</summary>
public static class RobloxLog
{
    /// <summary>Where Roblox writes its logs; BLOXCODE_ROBLOX_LOGS replaces it for testing.</summary>
    public static string Directory => Environment.GetEnvironmentVariable("BLOXCODE_ROBLOX_LOGS") is { Length: > 0 } test
        ? test
        : Path.Combine(Paths.LocalAppData, "Roblox", "logs");

    /// <summary>How often a followed log is checked for new lines; the Optimize page's quiet mode checks less often.</summary>
    public static TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Player logs only. Roblox's crash handler writes "…_Player_XXXX_CrashHandler_last.log" next to
    /// each player's own log; it has none of the game lines.
    /// </summary>
    private static IEnumerable<FileInfo> PlayerLogFiles(string? directory)
    {
        var dir = new DirectoryInfo(directory ?? Directory);
        return dir.Exists
            ? dir.EnumerateFiles("*_Player_*.log").Where(f => !f.Name.Contains("CrashHandler", StringComparison.OrdinalIgnoreCase))
            : Enumerable.Empty<FileInfo>();
    }

    /// <summary>The newest player log created at or after <paramref name="since"/>, if there is one yet.</summary>
    public static string? NewestPlayerLog(DateTime since, string? directory = null) =>
        PlayerLogFiles(directory)
            .Where(f => f.CreationTimeUtc >= since.AddSeconds(-5))
            .OrderByDescending(f => f.CreationTimeUtc)
            .FirstOrDefault()?.FullName;

    /// <summary>
    /// The logs of the players that may be open now: created since <paramref name="since"/>, or still
    /// being written (an open window from before, or one in the tray), oldest first.
    /// </summary>
    public static List<string> PlayerLogs(DateTime since, string? directory = null) =>
        PlayerLogFiles(directory)
            // Asked of each file: while Roblox keeps its log open, the folder's listing doesn't follow what is written.
            .Where(f => IsNew(f.CreationTimeUtc, since) || DateTime.UtcNow - File.GetLastWriteTimeUtc(f.FullName) < TimeSpan.FromMinutes(3))
            .OrderBy(f => f.CreationTimeUtc)
            .Select(f => f.FullName)
            .ToList();

    private static bool IsNew(DateTime created, DateTime since) => created >= since.AddSeconds(-5);

    /// <summary>A log from before <paramref name="since"/> that no Roblox has open any more: it crashed or was closed, and the game in it is over.</summary>
    public static bool IsLeftover(string path, DateTime since)
    {
        if (IsNew(File.GetCreationTimeUtc(path), since))
            return false;
        try
        {
            // Allowed only when nobody has it open to write.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Reads <paramref name="path"/> from the start and keeps reading what Roblox appends, until
    /// <paramref name="keepGoing"/> says stop or (with <paramref name="followNewer"/>) a newer log replaces it (returns that log's path).
    /// <paramref name="onCaughtUp"/> runs once, when everything already written has been read.
    /// </summary>
    public static async Task<string?> FollowAsync(string path, Action<string> onLine, Func<bool> keepGoing, DateTime since, CancellationToken ct,
        string? directory = null, Action? onCaughtUp = null, bool followNewer = true)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var nextCheck = DateTime.UtcNow;
        var buffer = new char[4096];
        // Roblox may be caught halfway through a line: it waits here for the rest, which would mean nothing alone.
        var pending = new System.Text.StringBuilder();

        while (!ct.IsCancellationRequested)
        {
            int read = await reader.ReadAsync(buffer.AsMemory(), ct);
            if (read > 0)
            {
                for (int start = 0; start < read;)
                {
                    int length = buffer.AsSpan(start, read - start).IndexOf('\n');
                    pending.Append(buffer, start, length < 0 ? read - start : length);
                    if (length < 0)
                        break;
                    start += length + 1;
                    string line = pending.ToString();
                    pending.Clear();
                    onLine(line.TrimEnd('\r'));
                }
                continue;
            }

            if (onCaughtUp is not null)
            {
                onCaughtUp();
                onCaughtUp = null;
            }

            if (!keepGoing())
                return null;

            // Roblox restarted (a new player process writes a new log): follow that one instead.
            if (followNewer && DateTime.UtcNow >= nextCheck)
            {
                nextCheck = DateTime.UtcNow.AddSeconds(3);
                if (NewestPlayerLog(since, directory) is { } newest && !string.Equals(newest, path, StringComparison.OrdinalIgnoreCase))
                    return newest;
            }
            await Task.Delay(PollInterval, ct);
        }
        return null;
    }
}

/// <summary>Name, creator and icon of a Roblox experience, from Roblox's public web APIs.</summary>
public sealed record GameInfo(long UniverseId, string Name, string Creator, string? IconUrl);

public static class RobloxGames
{
    /// <summary>How long the web gets to tell about a game, or where a server is.</summary>
    public static TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(12);

    private static readonly Dictionary<long, GameInfo> Cache = new();

    public static async Task<GameInfo?> GetAsync(HttpClient http, long placeId, long? universeId, CancellationToken ct)
    {
        // The history and Discord wait for this: with a server that never answers, they do without.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Patience);
        var stop = limit.Token;
        try
        {
            long universe = universeId ?? (await http.GetFromJsonAsync<UniverseReply>($"https://apis.roblox.com/universes/v1/places/{placeId}/universe", stop))?.UniverseId
                ?? throw new InvalidDataException("no universe for this place");
            lock (Cache)
                if (Cache.TryGetValue(universe, out var cached))
                    return cached;

            var games = await http.GetFromJsonAsync<DataReply<GameReply>>($"https://games.roblox.com/v1/games?universeIds={universe}", stop);
            if (games?.Data.FirstOrDefault() is not { } game)
                return null;

            string? icon = null;
            try
            {
                var icons = await http.GetFromJsonAsync<DataReply<IconReply>>(
                    $"https://thumbnails.roblox.com/v1/games/icons?universeIds={universe}&returnPolicy=PlaceHolder&size=512x512&format=Png&isCircular=false", stop);
                icon = icons?.Data.FirstOrDefault(i => i.State == "Completed")?.ImageUrl;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                Logger.Warn("RobloxGames::Icon", ex.Message);
            }

            var info = new GameInfo(universe, game.Name, game.Creator?.Name ?? "", icon);
            if (icon is not null)   // Kept without it, the game would go without a picture until the watcher ends.
                lock (Cache)
                    Cache[universe] = info;
            return info;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Logger.Warn("RobloxGames::Get", $"place {placeId}: {ex.Message}");
            return null;
        }
    }

    public static string GamePage(long placeId) => $"https://www.roblox.com/games/{placeId}";

    /// <summary>A web link that opens Roblox straight into this server (it works for friends, not just us).</summary>
    public static string JoinLink(GameSession session) =>
        $"https://www.roblox.com/games/start?placeId={session.PlaceId}&gameInstanceId={session.JobId}";

    private sealed record UniverseReply([property: JsonPropertyName("universeId")] long? UniverseId);
    private sealed record DataReply<T>([property: JsonPropertyName("data")] List<T> Data);
    private sealed record CreatorReply([property: JsonPropertyName("name")] string? Name);
    private sealed record GameReply([property: JsonPropertyName("name")] string Name, [property: JsonPropertyName("creator")] CreatorReply? Creator);
    private sealed record IconReply([property: JsonPropertyName("state")] string? State, [property: JsonPropertyName("imageUrl")] string? ImageUrl);
}

/// <summary>Roughly where a Roblox server is, from its public address (ipinfo.io, no account needed).</summary>
public static class ServerLocation
{
    private static readonly Dictionary<string, string?> Cache = new();

    public static async Task<string?> GetAsync(HttpClient http, string address, CancellationToken ct)
    {
        lock (Cache)
            if (Cache.TryGetValue(address, out var cached))
                return cached;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(RobloxGames.Patience);
            var reply = await http.GetFromJsonAsync<IpInfoReply>($"https://ipinfo.io/{address}/json", limit.Token);
            string? text = reply is null ? null : Describe(reply.City, reply.Region, reply.Country);
            lock (Cache)
                Cache[address] = text;
            return text;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Logger.Warn("ServerLocation::Get", ex.Message);
            return null;
        }
    }

    /// <summary>"São Paulo, BR", or "Frankfurt, Hesse, DE" when the region adds something.</summary>
    public static string? Describe(string? city, string? region, string? country)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(city))
            parts.Add(city.Trim());
        if (!string.IsNullOrWhiteSpace(region) && !string.Equals(region.Trim(), city?.Trim(), StringComparison.OrdinalIgnoreCase))
            parts.Add(region.Trim());
        if (!string.IsNullOrWhiteSpace(country))
            parts.Add(country.Trim());
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    private sealed record IpInfoReply(
        [property: JsonPropertyName("city")] string? City,
        [property: JsonPropertyName("region")] string? Region,
        [property: JsonPropertyName("country")] string? Country);
}
