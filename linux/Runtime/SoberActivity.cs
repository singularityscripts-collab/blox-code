using BloxCode.Core;
using BloxCode.Linux.Platform;

namespace BloxCode.Linux.Runtime;

/// <summary>
/// The Linux side of the activity watcher: while Sober runs, follows the Roblox log it writes
/// (~/.var/app/org.vinegarhq.Sober/data/sober/sober_logs/latest.log) with the same parser as
/// Windows, records the games played (the Home's recent games) and says where the server is,
/// through the desktop's own notifications (notify-send).
/// </summary>
public static class SoberActivity
{
    /// <summary>Sober's log; BLOXCODE_SOBER_LOG replaces it for testing.</summary>
    public static string LogPath => Environment.GetEnvironmentVariable("BLOXCODE_SOBER_LOG") is { Length: > 0 } test
        ? test
        : Path.Combine(Paths.Home, ".var", "app", "org.vinegarhq.Sober", "data", "sober", "sober_logs", "latest.log");

    public static bool IsWanted => Store.Settings.RememberGames || Store.Settings.ShowServerLocation || Tools.NeedsWatcher;

    /// <summary>
    /// Follows the log of the Sober started at <paramref name="launchedAt"/> until <paramref name="running"/>
    /// says it closed. Only one watcher at a time; a second launch leaves it to the first.
    /// </summary>
    /// <param name="notify">Title, text, and whether to ask for a sound.</param>
    /// <param name="openNote">Shows a game's notes; called from a worker thread.</param>
    public static async Task RunAsync(HttpClient http, DateTime launchedAt, Func<bool> running, Action<string, string, bool> notify, CancellationToken ct,
        Action<GameNote>? openNote = null)
    {
        const string ident = "SoberActivity::Run";
        using var gate = InstanceLock.TryAcquire("activity");
        if (gate is null)
        {
            Logger.Info(ident, "Another watcher already follows Sober");
            return;
        }

        // A slow PC takes a while to show Sober running: it gets a minute. Then Sober writes latest.log
        // afresh for each run; wait (up to another minute) until this run's is there.
        string path = LogPath;
        var deadline = DateTime.UtcNow.AddMinutes(1);
        bool seen = false;
        while (true)
        {
            bool up = running();
            if (up && File.Exists(path) && File.GetLastWriteTimeUtc(path) >= launchedAt.AddSeconds(-5))
                break;
            if (up && !seen)
                (seen, deadline) = (true, DateTime.UtcNow.AddMinutes(1));
            if (DateTime.UtcNow > deadline || (seen && !up))
            {
                Logger.Info(ident, $"No fresh Sober log at {path}");
                return;
            }
            await Task.Delay(1000, ct);
        }

        Logger.Info(ident, $"Following {path}");
        // Visits of a run that ended with the PC: they stopped when they were last seen, not now.
        if (Store.Settings.RememberGames)
            GameHistory.CloseDangling(DateTime.UtcNow, onlyLost: true);
        _ = Tools.LearnGamesAsync(http, ct);
        var parser = new ActivityParser();
        CancellationTokenSource? work = null;   // What is still being asked about the game open now.
        CancellationToken ForThisGame()
        {
            work?.Cancel();
            work = CancellationTokenSource.CreateLinkedTokenSource(ct);
            return work.Token;
        }
        bool live = false;
        var seenAt = DateTime.UtcNow;
        var timers = new TimerClock();
        bool StillRunning()
        {
            Store.FollowSettings();   // Changed in the menu while the game is open.
            if (live && parser.Current is { } current && Store.Settings.RememberGames && DateTime.UtcNow - seenAt >= GameHistory.SeenEvery)
            {
                seenAt = DateTime.UtcNow;
                GameHistory.Seen(new[] { current }, seenAt);
            }
            if (live)
                RingTimers(timers, parser.Current, notify);
            return running();
        }
        parser.Joined += session =>
        {
            if (!live)
                return;
            _ = OnJoinedAsync(http, session, notify, showNotice: true, ForThisGame(), ct);
            if (Tools.Current.Notes.FirstOrDefault(n => n.OpenOnJoin && n.IsFor(session.PlaceId, session.UniverseId)) is { } note)
                openNote?.Invoke(note);
        };
        parser.Dropped += (session, code) =>
        {
            Logger.Info(ident, $"Dropped from place {session.PlaceId}, reason {code}");
            if (live && Tools.Current.ExplainDrops && Disconnects.Explain(code) is var reason)
                notify(reason.Title, reason.Body, false);
        };
        parser.Left += session =>
        {
            work?.Cancel();
            Logger.Info(ident, $"Left place {session.PlaceId}");
            if (live && Store.Settings.RememberGames)
                GameHistory.Left(session);
        };

        try
        {
            await RobloxLog.FollowAsync(path, line =>
            {
                // One odd line must not end the watching for good.
                try { parser.Feed(line); }
                catch (Exception ex) { Logger.Warn(ident, $"Skipped a log line: {ex.Message}"); }
            }, StillRunning, launchedAt, ct, followNewer: false, onCaughtUp: () =>
            {
                live = true;
                if (parser.Current is { } current)
                    _ = OnJoinedAsync(http, current, notify, showNotice: false, ForThisGame(), ct);
            });
        }
        finally
        {
            work?.Cancel();
            if (Store.Settings.RememberGames)
                GameHistory.CloseDangling(DateTime.UtcNow);
            Logger.Info(ident, "Sober closed");
        }
    }

    private static void RingTimers(TimerClock clock, GameSession? playing, Action<string, string, bool> notify)
    {
        var data = Tools.Current;
        if (data.Timers.Count == 0 || clock.Due(data.Timers, playing is null ? Array.Empty<GameSession>() : new[] { playing }, DateTime.UtcNow) is not { Count: > 0 } due)
            return;
        notify(string.Join(", ", due.Select(t => t.Name).Distinct()), GameHistory.PlainName(due[0].Game), data.TimerSound);
    }

    /// <summary>Into the history at once: the name takes up to twelve seconds, and the player may have left by then.</summary>
    private static async Task RememberAsync(HttpClient http, GameSession session, CancellationToken watching)
    {
        GameHistory.Joined(session, null);
        try
        {
            if (await RobloxGames.GetAsync(http, session.PlaceId, session.UniverseId, watching) is { } game)
                GameHistory.Named(session, game);
        }
        catch (OperationCanceledException) { }
    }

    /// <param name="ct">Cancelled when the player leaves this game.</param>
    /// <param name="watching">Cancelled only when the watching ends.</param>
    private static async Task OnJoinedAsync(HttpClient http, GameSession session, Action<string, string, bool> notify, bool showNotice, CancellationToken ct, CancellationToken watching)
    {
        Logger.Info("SoberActivity::Joined", $"Joined place {session.PlaceId} ({session.Kind} server)");
        try
        {
            if (Store.Settings.RememberGames)
                _ = RememberAsync(http, session, watching);
            string? where = showNotice && Store.Settings.ShowServerLocation ? await ServerLocation.GetAsync(http, session.Address, ct) : null;
            if (showNotice && Tools.Current.WarnFarServer && session.Kind == ServerKind.Public
                && await ServerDistance.MeasureAsync(session.Address, ct) is { IsFar: true } distance)
                notify(where is null ? L.T("This server is far") : L.F($"This server is far: {where}"),
                    L.F($"It answers in about {distance.Server:0} ms. One in {distance.NearestCity} would take about {distance.Nearest:0} ms."), false);
            else if (showNotice && Store.Settings.ShowServerLocation)
            {
                notify(session.Kind == ServerKind.Public ? L.T("Connected to a server") : L.T("Connected to a private server"),
                    where is null ? L.T("Location unknown") : L.F($"Location: {where}"), false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Logger.Warn("SoberActivity::Joined", ex.Message);
        }
    }

    /// <summary>A desktop notification (GNOME, KDE, Cinnamon… all take notify-send); silently nothing without it.</summary>
    public static void Notify(string title, string body, bool sound)
    {
        var options = new List<string> { "--app-name=Blox Code", "--icon=bloxcode" };
        if (sound)
            options.Add("--hint=string:sound-name:message-new-instant");
        // "--": a timer may be called anything, "-t" included.
        _ = Proc.TryRunAsync("notify-send", options.Append("--").Append(title).Append(body).ToArray(), TimeSpan.FromSeconds(5));
    }
}
