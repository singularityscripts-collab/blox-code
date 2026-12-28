using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BloxCode.Core;

/// <summary>
/// "My games changed": asks Roblox's public games page when each marked game was last changed. It only
/// says that it changed: a small fix counts as much as a big update.
/// </summary>
public static class GameWatch
{
    public const int Most = 50;   // What one question to Roblox takes.
    private static readonly TimeSpan Every = TimeSpan.FromHours(1);

    /// <summary>Asks again, at most once an hour unless <paramref name="now"/>; returns the games whose change wasn't told yet, and takes them as told.</summary>
    public static async Task<List<WatchedGame>> CheckAsync(HttpClient http, bool now, CancellationToken ct)
    {
        var data = Tools.Current;
        if (data.Watched.Count == 0 || (!now && (DateTime.UtcNow - data.WatchedCheckedAt)?.Duration() < Every))
            return new();

        // One pinned by hand may not have its universe yet.
        var found = new Dictionary<long, long>();
        foreach (var game in data.Watched.Take(Most))
            if ((game.UniverseId ?? (await RobloxGames.GetAsync(http, game.PlaceId, null, ct))?.UniverseId) is { } universe)
                found[game.PlaceId] = universe;
        if (found.Count == 0)
            return new();
        try
        {
            string json = await http.GetStringAsync($"https://games.roblox.com/v1/games?universeIds={string.Join(',', found.Values.Distinct())}", ct);
            var updated = Parse(json);
            var fresh = new List<WatchedGame>();
            Tools.Update(d =>
            {
                fresh = Apply(d.Watched, found, updated);
                d.WatchedCheckedAt = DateTime.UtcNow;
            });
            return fresh;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            Logger.Warn("GameWatch::Check", ex.Message);
            return new();
        }
    }

    /// <summary>Universe → when it was last changed.</summary>
    public static Dictionary<long, DateTime> Parse(string json) =>
        (JsonSerializer.Deserialize<Reply>(json)?.Data ?? new()).Where(g => g is { Id: > 0, Updated: not null })
            .GroupBy(g => g.Id).ToDictionary(g => g.Key, g => g.First().Updated!.Value.UtcDateTime);

    /// <summary>Notes what Roblox said. The first time a game is asked about is the starting point, not news.</summary>
    public static List<WatchedGame> Apply(List<WatchedGame> watched, Dictionary<long, long> universes, Dictionary<long, DateTime> updated)
    {
        var fresh = new List<WatchedGame>();
        foreach (var game in watched)
        {
            if (!universes.TryGetValue(game.PlaceId, out long universe))
                continue;
            game.UniverseId = universe;
            if (!updated.TryGetValue(universe, out var when))
                continue;
            if (game.Told is { } told && when > told)
                fresh.Add(game);
            game.Updated = game.Told = when;
        }
        return fresh;
    }

    /// <summary>"Blox Fruits changed" or "3 of your games changed", and which.</summary>
    public static (string Title, string Body) Describe(List<WatchedGame> fresh) => fresh.Count == 1
        ? (L.F($"{GameHistory.PlainName(fresh[0].Game)} changed"), L.F($"Its makers changed it {GameHistory.Ago(fresh[0].Updated ?? DateTime.UtcNow)}."))
        : (L.F($"{fresh.Count} of your games changed"), string.Join(", ", fresh.Take(4).Select(g => GameHistory.PlainName(g.Game))) + (fresh.Count > 4 ? "…" : ""));

    private sealed record Reply([property: JsonPropertyName("data")] List<Game>? Data);
    private sealed record Game([property: JsonPropertyName("id")] long Id, [property: JsonPropertyName("updated")] DateTimeOffset? Updated);
}
