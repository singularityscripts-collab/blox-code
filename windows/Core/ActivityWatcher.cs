using System.Diagnostics;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace BloxCode.Core;

/// <summary>
/// Stays in the background while Roblox runs: reads every open player's log to see which game and
/// server it is in, shows that on Discord (Rich Presence), says roughly where the server is and keeps
/// the history. With several windows open (multi-instance) each log is followed on its own and
/// Discord shows the latest game. Ends by itself when the last Roblox player closes. One watcher at a
/// time: a newer launch takes over and picks up the windows that are already open.
/// </summary>
public static class ActivityWatcher
{
    private const string LockName = "BloxCode-Activity";
    private const string StopName = "BloxCode-Activity-Stop";

    /// <summary>
    /// How long a newer launch waits for the watcher before it. One whose game just closed may still be
    /// closing the programs that opened with Roblox, and each gets a few seconds to save its things.
    /// </summary>
    private static readonly TimeSpan HandOverPatience = TimeSpan.FromMinutes(1);

    /// <summary>How long until a log that couldn't be read is tried again.</summary>
    private static readonly TimeSpan ReadAgainAfter = TimeSpan.FromSeconds(5);

    /// <summary>The game being played, the one joined last when there are several; null between games. Only in the process that watches.</summary>
    public static GameSession? Playing { get; private set; }

    public static bool DiscordAvailable => Updater.DiscordAppId is not null;

    public static bool IsWanted =>
        Store.Settings.ShowServerLocation || Store.Settings.RememberGames || MultiInstance.IsWanted
        || (Store.Settings.DiscordRichPresence && DiscordAvailable) || Integrations.WantsWatcher || Store.Settings.BreakReminderMinutes > 0
        || Store.Settings.Optimizer.NeedsWatcher || Prefetch.IsWanted || Tools.NeedsWatcher;

    /// <summary>Some Blox Code process is watching Roblox now (the name exists exactly while one does).</summary>
    public static bool IsRunning
    {
        get
        {
            try
            {
                if (!Semaphore.TryOpenExisting(LockName, out var gate))
                    return false;
                gate.Dispose();
            }
            catch (UnauthorizedAccessException) { }   // A Blox Code opened as administrator.
            return true;
        }
    }

    /// <param name="launchedAt">When Roblox was started; its log is the first one created after this.</param>
    /// <param name="notify">Shows a notice; called from a worker thread.</param>
    /// <param name="openNote">Shows a game's notes over it; called from a worker thread.</param>
    public static async Task RunAsync(HttpClient http, DateTime launchedAt, Action<Notice> notify, Action<GameNote>? openNote = null)
    {
        const string ident = "ActivityWatcher::Run";

        // A named semaphore, not a mutex: async code may release it from another thread.
        using var gate = new Semaphore(1, 1, LockName);
        using var stopSignal = new EventWaitHandle(false, EventResetMode.AutoReset, StopName);
        bool first = gate.WaitOne(0);
        if (!first)
        {
            Logger.Info(ident, "Taking over from the previous watcher");
            stopSignal.Set();
            for (var waiting = Stopwatch.StartNew(); !gate.WaitOne(0); await Task.Delay(100))
            {
                if (waiting.Elapsed < HandOverPatience)
                    continue;
                Logger.Warn(ident, "The previous watcher didn't stop; leaving it running");
                return;
            }
        }

        stopSignal.Reset();
        // Visits of a watcher that ended with the PC: they stopped when they were last seen, not now.
        if (first && Store.Settings.RememberGames)
            GameHistory.CloseDangling(DateTime.UtcNow, onlyLost: true);
        using var cts = new CancellationTokenSource();
        _ = Tools.LearnGamesAsync(http, cts.Token);
        void Stop()
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }   // Asked to just as it ended by itself; thrown from here, it would take the program down.
        }
        var stopWait = ThreadPool.RegisterWaitForSingleObject(stopSignal, (_, _) => Stop(), null, Timeout.Infinite, executeOnlyOnce: true);
        // There even when turned off: it can be turned on in the middle of the game. It connects when there is something to show.
        using var discord = Updater.DiscordAppId is { } appId ? new DiscordRpc(appId) : null;
        bool tookOver = false;
        // A Roblox update that came out meanwhile is fetched while you play, slowly (on a weak PC, once you stop).
        using var playing = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        var fetching = Optimizer.DownloadsWait ? Task.FromResult(false) : PrefetchAsync(http, whilePlaying: true, playing.Token);
        using var probe = new SessionProbe();
        var optimizer = new PlaySession(launchedAt) { Probe = probe.Sample };

        try
        {
            Logger.Info(ident, $"Watching (Discord: {(discord is not null && Store.Settings.DiscordRichPresence ? "on" : "off")}, server location: {(Store.Settings.ShowServerLocation ? "on" : "off")}, multi-instance: {(MultiInstance.IsHeld ? "on" : "off")})");
            await new Watch(http, launchedAt, discord, notify, openNote, optimizer).RunAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            tookOver = true;
        }
        catch (Exception ex)
        {
            Logger.Error(ident, ex);
        }
        finally
        {
            // A newer watcher carries on with the same windows; only a real end closes open visits.
            if (Store.Settings.RememberGames && !tookOver)
                GameHistory.CloseDangling(DateTime.UtcNow);
            // The same goes for the power plan and priorities: the newer one finds them in State.json.
            if (!tookOver)
            {
                try
                {
                    optimizer.Stop();
                    Optimizer.RestorePlayChanges();
                }
                catch (Exception ex) { Logger.Warn(ident, $"Optimizer: {ex.Message}"); }
            }
            // Every Roblox window is closed: so are the programs that opened with it.
            if (!tookOver)
            {
                Integrations.CloseAll();
                // Roblox may have updated itself while it ran; the next link must still reach Blox Code.
                Installer.ReclaimLinksFromRoblox();
            }
            if (discord?.IsConnected == true && !tookOver)
            {
                try { await discord.SetActivityAsync(null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            }
            // The line is free now: what is missing of the next Roblox comes at full speed.
            playing.Cancel();
            if (!await fetching && !tookOver)
                await PrefetchAsync(http, whilePlaying: false, cts.Token);
            stopWait.Unregister(null);
            gate.Release();
            Logger.Info(ident, tookOver ? "Handed over to a newer launch" : "Stopped");
        }
    }

    /// <summary>Gives way to a newer watcher (the token) and to any launch that starts, which goes on from where it was.</summary>
    /// <returns>Whether there is nothing left to fetch.</returns>
    private static async Task<bool> PrefetchAsync(HttpClient http, bool whilePlaying, CancellationToken stop)
    {
        try
        {
            if (whilePlaying)
                await Task.Delay(Prefetch.Delay, stop);
            using var ended = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var download = Prefetch.RunAsync(http, ended.Token, whilePlaying: whilePlaying);
            while (await Task.WhenAny(download, Task.Delay(1000, CancellationToken.None)) != download)
                if (LaunchGate.IsTaken(LaunchGate.Launch))
                    ended.Cancel();
            await download;
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            Logger.Warn("ActivityWatcher::Prefetch", ex.Message);
            return false;
        }
    }

    /// <summary>One run of the watcher: a follower per player log, and the sessions they report.</summary>
    private sealed class Watch(HttpClient http, DateTime launchedAt, DiscordRpc? discord, Action<Notice> notify, Action<GameNote>? openNote, PlaySession optimizer)
    {
        private readonly Dictionary<string, Follower> _followers = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _sync = new();
        private readonly RobloxRunning _running = new();
        private readonly BreakReminder _break = new(TimeSpan.FromMinutes(Store.Settings.BreakReminderMinutes));
        private static readonly TimeSpan ReclaimEvery = TimeSpan.FromSeconds(15);
        private DateTime _lastReclaim = DateTime.UtcNow;

        private sealed class Follower
        {
            public required string Log;
            public Task? Task;
            public GameSession? Session;
            public CancellationTokenSource? Work;
            public DateTime LastLine = DateTime.UtcNow;
            public bool Live;
        }

        public async Task RunAsync(CancellationToken ct)
        {
            var started = DateTime.UtcNow;
            try
            {
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        if (Round(started, ct))
                            return;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // One bad round (a log deleted as it was listed, say) must not end the watching:
                        // the history, the timers and what the Optimize page changed all hang on it.
                        Logger.Warn("ActivityWatcher::Round", ex.Message);
                        if (_running.Count() == 0 && DateTime.UtcNow - started > TimeSpan.FromSeconds(15))
                            return;   // Whatever keeps failing, there is no Roblox left to watch.
                    }
                    await Task.Delay(Optimizer.IsQuiet ? 4000 : 2000, ct);
                }
            }
            finally
            {
                lock (_sync)
                {
                    foreach (var f in _followers.Values)
                        f.Work?.Cancel();
                    Playing = null;
                }
            }
        }

        /// <summary>One look at the windows and logs there are now; true when there is nothing left to watch.</summary>
        private bool Round(DateTime started, CancellationToken ct)
        {
            FollowSettings(ct);
            Optimize(started);
            foreach (string log in RobloxLog.PlayerLogs(launchedAt))
                lock (_sync)
                    if (!_followers.ContainsKey(log) && !RobloxLog.IsLeftover(log, launchedAt))
                        Start(log, ct);

            int players = _running.Count();
            bool any;
            lock (_sync) any = _followers.Count > 0;
            if (players == 0 && (any || DateTime.UtcNow - started > TimeSpan.FromSeconds(15)))
                return true;   // Every window closed (or Roblox never really started).
            // No log to read, and nothing that works without one (programs that close with Roblox, for example).
            if (players > 0 && !any && DateTime.UtcNow - started > TimeSpan.FromSeconds(60)
                && !MultiInstance.IsHeld && !Integrations.WantsWatcher && !_options.NeedsWatcher && !Prefetch.IsWanted && !Tools.WorksWithoutLog)
                return true;

            EndSessionsOfClosedWindows(players);
            NoteOpenVisits();
            RemindOfBreak();
            RingTimers();
            // Roblox's player and updater register roblox: links for themselves as they start or
            // update; taking them back only at Blox Code's next start left links opening plain Roblox.
            if (DateTime.UtcNow - _lastReclaim > ReclaimEvery)
            {
                _lastReclaim = DateTime.UtcNow;
                Installer.ReclaimLinksFromRoblox();
                // Discord opened (or restarted) in the middle of the game: until the next one it would show nothing.
                if (discord?.CanCatchUp == true)
                    _ = CatchUpAsync(discord, ct);
            }
            return false;
        }

        private static async Task CatchUpAsync(DiscordRpc discord, CancellationToken ct)
        {
            try { await discord.CatchUpAsync(ct); }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException) { }
        }

        private DateTime _notedAt = DateTime.UtcNow;

        /// <summary>Once a minute, so a visit cut short by a power cut is still as long as it was.</summary>
        private void NoteOpenVisits()
        {
            var now = DateTime.UtcNow;
            if (!Store.Settings.RememberGames || now - _notedAt < GameHistory.SeenEvery)
                return;
            _notedAt = now;
            List<GameSession> open;
            lock (_sync)
                open = _followers.Values.Select(f => f.Session).OfType<GameSession>().ToList();
            if (open.Count > 0)
                GameHistory.Seen(open, now);
        }

        private OptimizerSettings _options = Store.Settings.Optimizer;
        private bool _onDiscord = Store.Settings.DiscordRichPresence;

        /// <summary>What was changed in the menu while the game is open works from the next round on.</summary>
        private void FollowSettings(CancellationToken ct)
        {
            if (!Store.FollowSettings())
                return;
            _options = Store.Settings.Optimizer;
            _break.Every = TimeSpan.FromMinutes(Store.Settings.BreakReminderMinutes);
            if (discord is null || _onDiscord == Store.Settings.DiscordRichPresence)
                return;
            _onDiscord = Store.Settings.DiscordRichPresence;
            Logger.Info("ActivityWatcher::Settings", $"Discord: {(_onDiscord ? "on" : "off")}");
            _ = _onDiscord ? ShowLatestAsync(ct) : HideAsync(discord, ct);
        }

        private static async Task HideAsync(DiscordRpc discord, CancellationToken ct)
        {
            try { await discord.SetActivityAsync(null, ct); }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException) { }
        }

        /// <summary>The Optimize page's part of each round.</summary>
        private void Optimize(DateTime started)
        {
            try
            {
                // The launch window has gone by then.
                if (DateTime.UtcNow - started > TimeSpan.FromSeconds(10))
                    Optimizer.StepBack();
                optimizer.Tick(DateTime.UtcNow, _options);
            }
            catch (Exception ex)
            {
                // Watching the game matters more than tuning it.
                Logger.Warn("ActivityWatcher::Optimize", ex.Message);
            }
        }

        /// <summary>After the chosen stretch of continuous play, a gentle notice (Settings → Remind me to take a break).</summary>
        private void RemindOfBreak()
        {
            bool playing;
            lock (_sync) playing = _followers.Values.Any(f => f.Session is not null);
            if (_break.Tick(playing, DateTime.UtcNow, out var played))
            {
                Logger.Info("ActivityWatcher::Break", $"Reminding of a break after {played}");
                notify(new(L.T("Time for a break?"), L.F($"You've been playing for {GameHistory.Duration(played)}. Stretch, drink some water.")));
            }
        }

        private readonly TimerClock _timers = new();

        /// <summary>The Tools page's timers of the games open now.</summary>
        private void RingTimers()
        {
            var data = Tools.Current;
            if (data.Timers.Count == 0)
                return;
            List<GameSession> playing;
            lock (_sync) playing = _followers.Values.Select(f => f.Session).OfType<GameSession>().ToList();
            if (_timers.Due(data.Timers, playing, DateTime.UtcNow) is not { Count: > 0 } due)
                return;
            Logger.Info("ActivityWatcher::Timers", $"{due.Count} due");
            var first = due[0];
            notify(new(string.Join(", ", due.Select(t => t.Name).Distinct()),
                due.Count > 1 ? GameHistory.PlainName(first.Game)
                    : L.F($"{GameHistory.PlainName(first.Game)}, {(first.Minutes == 1 ? L.T("every minute") : L.F($"every {first.Minutes} min"))}"),
                Sound: data.TimerSound));
        }

        /// <summary>The connection was lost: why, in plain words, and the way back when there is one.</summary>
        private void OnDropped(Follower follower, GameSession session, int code)
        {
            if (!follower.Live || !Tools.Current.ExplainDrops)
                return;
            Logger.Info("ActivityWatcher::Dropped", $"Place {session.PlaceId}, reason {code}");
            var reason = Disconnects.Explain(code);
            bool back = reason.CanReturn && session.Kind == ServerKind.Public;
            // Only on a click: going back by itself would be playing for the player.
            notify(new(reason.Title, reason.Body, back ? L.T("Back to the same server") : null,
                Run: back ? () => Launch(ServerBrowser.JoinArgs(session.PlaceId, session.JobId)) : null, Stay: TimeSpan.FromSeconds(back ? 45 : 15)));
        }

        private static void Launch(string link)
        {
            try
            {
                // Asked for with a click just now: no need to ask again.
                var start = new ProcessStartInfo(Paths.Process) { ArgumentList = { "-quiet", "-player", link } };
                Process.Start(start)?.Dispose();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException) { Logger.Error("ActivityWatcher::Launch", ex); }
        }

        private static void ChooseServer(GameSession session, string game)
        {
            var window = new UI.ServerBrowserWindow(null, session.PlaceId, game);
            window.Closed += (_, _) =>
            {
                if (window.Choice is { } link)
                    Launch(link);
            };
            window.Show();
        }

        /// <summary>The far-server notice, or null when the server is near enough or couldn't be measured.</summary>
        private async Task<Notice?> FarNoticeAsync(GameSession session, string? where, Task<GameInfo?> game, CancellationToken ct)
        {
            if (session.Kind != ServerKind.Public || !Tools.Current.WarnFarServer
                || await ServerDistance.MeasureAsync(session.Address, ct) is not { IsFar: true } distance)
                return null;
            Logger.Info("ActivityWatcher::Far", $"{distance.Server:0} ms; {distance.NearestCity} answers in {distance.Nearest:0} ms");
            string name = (await game)?.Name ?? L.T("a Roblox game");
            return new(where is null ? L.T("This server is far") : L.F($"This server is far: {where}"),
                L.F($"It answers in about {distance.Server:0} ms. One in {distance.NearestCity} would take about {distance.Nearest:0} ms."),
                L.T("Choose a server…"), Run: () => ChooseServer(session, GameHistory.PlainName(name)), Stay: TimeSpan.FromSeconds(20));
        }

        private void Start(string log, CancellationToken ct)
        {
            Logger.Info("ActivityWatcher::Watch", $"Reading {Path.GetFileName(log)}");
            var parser = new ActivityParser();
            var follower = new Follower { Log = log };
            _followers[log] = follower;
            parser.Joined += session => OnJoined(follower, session, ct);
            parser.Left += session => OnLeft(follower, session, ct);
            parser.Dropped += (session, code) => OnDropped(follower, session, code);

            // On the thread pool, so the first lines (read synchronously) never run under _sync.
            follower.Task = Task.Run(() => ReadAsync(follower, () => RobloxLog.FollowAsync(log, line =>
            {
                follower.LastLine = DateTime.UtcNow;
                // One odd line must not end the reading of this window for good.
                try { parser.Feed(line); }
                catch (Exception ex) { Logger.Warn("ActivityWatcher::Feed", $"Skipped a log line: {ex.Message}"); }
            }, () => true, launchedAt, ct, followNewer: false, onCaughtUp: () =>
            {
                follower.Live = true;
                // Already in a game when we started reading (a late attach): show it, without the notice.
                // Unless it was joined after this launch: a Roblox that was in the tray took the link, in its old log.
                if (parser.Current is { } current)
                    OnJoined(follower, current, ct, lateAttach: current.JoinedAt < launchedAt);
            }), ct));
        }

        /// <summary>A log that can't be read now (held by an antivirus) is let go, so that a later round starts it again.</summary>
        private async Task ReadAsync(Follower follower, Func<Task> read, CancellationToken ct)
        {
            try { await read(); }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.Warn("ActivityWatcher::Read", $"{Path.GetFileName(follower.Log)}: {ex.Message}");
                try { await Task.Delay(ReadAgainAfter, ct); }
                catch (OperationCanceledException) { return; }
                lock (_sync)
                    if (_followers.GetValueOrDefault(follower.Log) == follower)
                        _followers.Remove(follower.Log);
            }
        }

        private void OnJoined(Follower follower, GameSession session, CancellationToken ct, bool lateAttach = false)
        {
            if (!follower.Live && !lateAttach)
                return;   // An old join in a log read from the start: only the latest counts.
            lock (_sync)
            {
                follower.Work?.Cancel();
                follower.Work = CancellationTokenSource.CreateLinkedTokenSource(ct);
                follower.Session = session;
                Playing = session;
            }
            _ = OnJoinedAsync(session, showNotice: !lateAttach, follower.Work.Token, ct);
            if (!lateAttach && Tools.Current.Notes.FirstOrDefault(n => n.OpenOnJoin && n.IsFor(session.PlaceId, session.UniverseId)) is { } note)
                openNote?.Invoke(note);
        }

        private void OnLeft(Follower follower, GameSession session, CancellationToken ct)
        {
            if (!follower.Live)
                return;
            lock (_sync)
            {
                follower.Work?.Cancel();
                follower.Session = null;
                Playing = Latest();
            }
            Logger.Info("ActivityWatcher::Left", $"Left place {session.PlaceId}");
            if (Store.Settings.RememberGames)
                GameHistory.Left(session);
            _ = ShowLatestAsync(ct);
        }

        /// <summary>
        /// A window closed without a "leave" in its log (killed, crashed, closed mid-game): when fewer
        /// players run than sessions are open, the sessions whose logs went quiet longest are over.
        /// </summary>
        private void EndSessionsOfClosedWindows(int players)
        {
            List<Follower> ended;
            lock (_sync)
            {
                var open = _followers.Values.Where(f => f.Session is not null).ToList();
                int extra = open.Count - players;
                if (extra <= 0)
                    return;
                ended = open.Where(f => DateTime.UtcNow - f.LastLine > TimeSpan.FromSeconds(10))
                    .OrderBy(f => f.LastLine).Take(extra).ToList();
            }
            foreach (var f in ended)
            {
                GameSession? session;
                lock (_sync)
                {
                    session = f.Session;
                    if (session is null)
                        continue;   // Its log said so in the meantime.
                    f.Work?.Cancel();
                    f.Session = null;
                    Playing = Latest();
                }
                Logger.Info("ActivityWatcher::Left", $"Window with place {session.PlaceId} closed");
                if (Store.Settings.RememberGames)
                    GameHistory.Left(session, f.LastLine);
            }
            if (ended.Count > 0)
                _ = ShowLatestAsync(CancellationToken.None);
        }

        private GameSession? Latest() =>
            _followers.Values.Select(f => f.Session).OfType<GameSession>().OrderByDescending(s => s.JoinedAt).FirstOrDefault();

        /// <summary>Discord shows the game joined last among the windows still in one, or nothing.</summary>
        private async Task ShowLatestAsync(CancellationToken ct)
        {
            if (discord is null || !_onDiscord)
                return;
            GameSession? latest;
            lock (_sync)
                latest = Latest();
            try
            {
                if (latest is null)
                    await discord.SetActivityAsync(null, ct);
                else
                {
                    var game = await RobloxGames.GetAsync(http, latest.PlaceId, latest.UniverseId, ct);
                    lock (_sync)
                        if (Latest() != latest)
                            return;   // Joined or left another meanwhile, which shows itself.
                    await discord.SetActivityAsync(BuildActivity(latest, game), ct);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException)
            {
            }
        }

        /// <summary>Into the history at once: the name takes up to twelve seconds, and the player may have left by then.</summary>
        private async Task<GameInfo?> RememberAsync(GameSession session, CancellationToken watching)
        {
            GameHistory.Joined(session, null);
            var game = await RobloxGames.GetAsync(http, session.PlaceId, session.UniverseId, watching);
            if (game is not null)
                GameHistory.Named(session, game);
            return game;
        }

        /// <param name="ct">Cancelled when the player leaves this game.</param>
        /// <param name="watching">Cancelled only when this watcher stops.</param>
        private async Task OnJoinedAsync(GameSession session, bool showNotice, CancellationToken ct, CancellationToken watching)
        {
            Logger.Info("ActivityWatcher::Joined", $"Joined place {session.PlaceId} ({session.Kind} server)");
            try
            {
                var location = showNotice && Store.Settings.ShowServerLocation
                    ? ServerLocation.GetAsync(http, session.Address, ct)
                    : Task.FromResult<string?>(null);
                bool far = showNotice && Tools.Current.WarnFarServer;
                var game = showNotice && Store.Settings.RememberGames ? RememberAsync(session, watching)
                    : (discord is not null && _onDiscord) || far ? RobloxGames.GetAsync(http, session.PlaceId, session.UniverseId, ct)
                    : Task.FromResult<GameInfo?>(null);

                string? where = await location;
                if (far && await FarNoticeAsync(session, where, game, ct) is { } farNotice)
                {
                    ct.ThrowIfCancellationRequested();
                    notify(farNotice);
                }
                else if (showNotice && Store.Settings.ShowServerLocation)
                {
                    ct.ThrowIfCancellationRequested();
                    // A public server can be shared: the invite link opens this very server (also pasted into Blox Code's bar).
                    notify(new(session.Kind == ServerKind.Public ? L.T("Connected to a server") : L.T("Connected to a private server"),
                        where is null ? L.T("Location unknown") : L.F($"Location: {where}"),
                        L.T("Copy invite link"), session.Kind == ServerKind.Public ? RobloxGames.JoinLink(session) : null));
                }

                if (discord is not null && _onDiscord)
                {
                    var info = await game ?? await RobloxGames.GetAsync(http, session.PlaceId, session.UniverseId, ct);   // Turned on just now, nobody asked yet.
                    ct.ThrowIfCancellationRequested();
                    await discord.SetActivityAsync(BuildActivity(session, info), ct);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Logger.Warn("ActivityWatcher::Joined", ex.Message);
            }
        }
    }

    /// <summary>What Discord shows: the game, who made it, how long, and buttons to its page (and server).</summary>
    public static JsonObject BuildActivity(GameSession session, GameInfo? game)
    {
        string name = Clip(game?.Name is { Length: > 0 } n ? n : L.T("a Roblox game"), 128);
        var assets = new JsonObject { ["large_text"] = name };
        if (game?.IconUrl is { } icon)
            assets["large_image"] = icon;
        if (BloxCodeIcon is { } bloxIcon)
        {
            assets["small_image"] = bloxIcon;
            assets["small_text"] = $"Blox Code v{Updater.Current}";
        }

        var buttons = new JsonArray();
        if (Store.Settings.DiscordJoinButton && session.Kind == ServerKind.Public)
            buttons.Add(new JsonObject { ["label"] = L.T("Join server"), ["url"] = RobloxGames.JoinLink(session) });
        buttons.Add(new JsonObject { ["label"] = L.T("See game page"), ["url"] = RobloxGames.GamePage(session.PlaceId) });

        var activity = new JsonObject
        {
            ["type"] = 0,
            ["details"] = name.Length >= 2 ? name : name + " ",
            ["timestamps"] = new JsonObject { ["start"] = new DateTimeOffset(session.JoinedAt).ToUnixTimeSeconds() },
            ["assets"] = assets,
            ["buttons"] = buttons,
        };
        string state = session.Kind != ServerKind.Public ? L.T("In a private server")
            : game?.Creator is { Length: > 0 } creator ? L.F($"by {creator}") : "";
        if (state.Length >= 2)
            activity["state"] = Clip(state, 128);
        return activity;
    }

    /// <summary>Bit, from the repository Blox Code updates from (Discord loads images by URL).</summary>
    private static string? BloxCodeIcon =>
        Updater.Homepage is { } home && home.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)
            ? home.Replace("https://github.com/", "https://raw.githubusercontent.com/", StringComparison.OrdinalIgnoreCase).TrimEnd('/') + "/main/linux/Assets/bloxcode-256.png"
            : null;

    /// <summary>At most <paramref name="max"/> characters, ending in … when cut; never splits an emoji (a surrogate pair) in two.</summary>
    public static string Clip(string text, int max)
    {
        if (text.Length <= max)
            return text;
        int keep = max - 1;
        if (char.IsHighSurrogate(text[keep - 1]))
            keep--;
        return text[..keep] + "…";
    }

    /// <summary>How many Roblox players are open, asked of Windows at most every two seconds.</summary>
    private sealed class RobloxRunning
    {
        private DateTime _checked;
        private int _count = 1;

        public int Count()
        {
            if (DateTime.UtcNow - _checked < TimeSpan.FromSeconds(2))
                return _count;
            _checked = DateTime.UtcNow;
            _count = MultiInstance.RunningPlayers();
            return _count;
        }
    }
}
