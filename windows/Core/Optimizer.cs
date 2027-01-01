namespace BloxCode.Core;

/// <summary>
/// Makes room for Roblox while it runs, and puts everything back. Every change follows the same
/// rule: the previous value is saved to State.json first, then the change is made, so whatever
/// happens to this process (a crash, a power cut) a later start of Blox Code can still undo it.
/// All of it is done from outside Roblox with ordinary Windows calls; when Roblox refuses, that is
/// logged and left alone.
/// </summary>
public static class Optimizer
{
    public const string PlayerProcess = "RobloxPlayerBeta";

    /// <summary>What reads and changes Windows. A sandboxed run only reads.</summary>
    public static IOptimizerSystem Pc { get; set; } = Paths.IsXdg ? new ReadOnlyOptimizerSystem(new WindowsOptimizerSystem()) : new WindowsOptimizerSystem();

    private static IDisposable? Lock() => Store.CrossProcessLock("BloxCode-Optimizer");

    // ---- Power plan ------------------------------------------------------------------------------

    /// <summary>Switches to a high performance plan this PC has. Not on battery, and not when one is active already.</summary>
    public static void ApplyPowerPlan()
    {
        const string ident = "Optimizer::PowerPlan";
        using var _ = Lock();
        Store.SaveState();   // Also brings in what another Blox Code process saved.
        if (Pc.OnBattery)
        {
            RestorePowerPlan();
            return;
        }
        if (Pc.ActivePowerPlan() is not { } active)
            return;
        if (Store.State.PowerPlan is { } earlier)
        {
            // Ours is still on (another window, or a crash): keep the plan from before it.
            if (earlier.Applied == active)
                return;
            Store.State.PowerPlan = null;   // Someone chose another plan since; that is the one to come back to.
        }
        var plans = Pc.PowerPlans();
        if (plans.Any(p => p.Id == active && p.IsHighPerformance))
        {
            Store.SaveState();
            return;
        }
        if (plans.FirstOrDefault(p => p.IsHighPerformance) is not { } best)
        {
            ApplyPowerMode(ident);
            return;
        }
        Store.State.PowerPlan = new PowerPlanUndo { Previous = active, Applied = best.Id };
        if (!Store.SaveState())
        {
            Store.State.PowerPlan = null;
            return;
        }
        if (Pc.SetPowerPlan(best.Id))
        {
            Logger.Info(ident, $"High performance plan {best.Id} on (was {active})");
            return;
        }
        Logger.Warn(ident, "Windows didn't switch the power plan");
        Store.State.PowerPlan = null;
        Store.SaveState();
    }

    /// <summary>"Best performance" in Windows' power settings.</summary>
    public static readonly Guid BestPerformance = new("ded574b5-45a0-4f42-8737-46345c09c238");

    /// <summary>Many laptops have only the balanced plan; the power mode on top of it is their way to go faster.</summary>
    private static void ApplyPowerMode(string ident)
    {
        var now = Pc.PowerMode();
        if (Store.State.PowerMode is { } earlier)
        {
            if (earlier.Applied == now)
                return;
            Store.State.PowerMode = null;
        }
        if (now is null || now == BestPerformance)
        {
            Store.SaveState();
            Logger.Info(ident, now is null ? "This PC has no high performance plan; leaving the current one" : "Windows is already set to best performance");
            return;
        }
        Store.State.PowerMode = new PowerPlanUndo { Previous = now.Value, Applied = BestPerformance };
        if (Store.SaveState() && Pc.SetPowerMode(BestPerformance) && Pc.PowerMode() == BestPerformance)
        {
            Logger.Info(ident, $"Power mode set to best performance (was {now})");
            return;
        }
        Logger.Info(ident, "Windows didn't switch the power mode; leaving it as it is");
        Store.State.PowerMode = null;
        Store.SaveState();
    }

    private static void RestorePowerMode()
    {
        if (Store.State.PowerMode is not { } undo)
            return;
        if (Pc.PowerMode() == undo.Applied)
        {
            if (!Pc.SetPowerMode(undo.Previous))
            {
                Logger.Warn("Optimizer::PowerPlan", "Couldn't restore the power mode; trying again next time");
                return;
            }
            Logger.Info("Optimizer::PowerPlan", $"Back to power mode {undo.Previous}");
        }
        Store.State.PowerMode = null;
        Store.SaveState();
    }

    /// <summary>Back to the plan from before, unless the user has picked another one meanwhile.</summary>
    public static void RestorePowerPlan()
    {
        const string ident = "Optimizer::PowerPlan";
        using var _ = Lock();
        Store.SaveState();
        RestorePowerMode();
        if (Store.State.PowerPlan is not { } undo)
            return;
        if (Pc.ActivePowerPlan() == undo.Applied)
        {
            if (Pc.SetPowerPlan(undo.Previous))
                Logger.Info(ident, $"Back to plan {undo.Previous}");
            else if (Pc.PowerPlans().Any(p => p.Id == undo.Previous))
            {
                Logger.Warn(ident, "Couldn't restore the power plan; trying again next time");
                return;
            }
        }
        Store.State.PowerPlan = null;
        Store.SaveState();
    }

    // ---- Resolution while playing ----------------------------------------------------------------

    /// <summary>
    /// The smaller sizes worth offering: the same shape as the screen's (anything else would be
    /// stretched), and still large enough for Roblox's own menus.
    /// </summary>
    public static IReadOnlyList<DisplayMode> PlayResolutions()
    {
        // While ours is on, what counts is the size Windows goes back to, which only its settings know.
        if (Store.State.LowResolution || Pc.CurrentDisplayMode() is not { } now)
            return Array.Empty<DisplayMode>();
        double shape = (double)now.Width / now.Height;
        return Pc.DisplayModes().Where(m => m.Width < now.Width && m.Height < now.Height && m.Height >= 540 && Math.Abs((double)m.Width / m.Height - shape) < 0.02).ToList();
    }

    public static bool ApplyResolution(string size)
    {
        const string ident = "Optimizer::Resolution";
        using var _ = Lock();
        Store.SaveState();
        if (Pc.CurrentDisplayMode() is not { } now || now.Size == size)
            return false;
        if (Pc.DisplayModes().FirstOrDefault(m => m.Size == size) is not { } mode)
        {
            Logger.Info(ident, $"The main screen doesn't have {size}; leaving it as it is");
            return false;
        }
        Store.State.LowResolution = true;
        if (Store.SaveState() && Pc.SetDisplayMode(mode))
        {
            Logger.Info(ident, $"Main screen at {mode.Size}, {mode.Hz} Hz (was {now.Size})");
            return true;
        }
        Logger.Warn(ident, $"Windows didn't switch to {size}");
        Store.State.LowResolution = false;
        Store.SaveState();
        return false;
    }

    public static void RestoreResolution()
    {
        using var _ = Lock();
        Store.SaveState();
        if (!Store.State.LowResolution)
            return;
        if (!Pc.SetDisplayMode(null))
        {
            Logger.Warn("Optimizer::Resolution", "Couldn't go back to the normal resolution; trying again next time");
            return;
        }
        Logger.Info("Optimizer::Resolution", "Back to the normal resolution");
        Store.State.LowResolution = false;
        Store.SaveState();
    }

    // ---- Roblox's FPS limit ----------------------------------------------------------------------

    /// <summary>Roblox's settings file, or another one in the tests.</summary>
    public static string? RobloxSettingsPath { get; set; }

    /// <summary>Roblox reads its settings when it starts and writes them when it closes: with any copy open, even a hidden one, a change is lost.</summary>
    public static bool CanChangeRobloxSettings => Pc.Processes(PlayerProcess).Count == 0;

    public static bool SetFrameCap(int cap)
    {
        using var _ = Lock();
        Store.SaveState();
        if (!CanChangeRobloxSettings || RobloxSettingsFile.ReadFrameCap(RobloxSettingsPath) is not { } now || now == cap)
            return false;
        static string Text(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var earlier = Store.State.FrameCap;
        // A second round still leads back to where the user started.
        Store.State.FrameCap = new ValueUndo { Before = earlier?.After == Text(now) ? earlier.Before : Text(now), After = Text(cap) };
        Store.State.FrameCapUndoWaits = false;
        if (Store.SaveState() && RobloxSettingsFile.WriteFrameCap(cap, RobloxSettingsPath))
            return true;
        Store.State.FrameCap = earlier;
        Store.SaveState();
        return false;
    }

    public static void RestoreFrameCap()
    {
        using var _ = Lock();
        Store.SaveState();
        if (Store.State.FrameCap is not { } undo)
            return;
        int? now = CanChangeRobloxSettings ? RobloxSettingsFile.ReadFrameCap(RobloxSettingsPath) : null;
        // Changed in Roblox's own menu since: that's the user's.
        bool ours = now?.ToString(System.Globalization.CultureInfo.InvariantCulture) == undo.After;
        // Roblox or another program has the file: the note stays, for the next time.
        if (File.Exists(RobloxSettingsPath ?? RobloxSettingsFile.DefaultPath)
            && (now is null || ours && int.TryParse(undo.Before, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out int before)
                && !RobloxSettingsFile.PutFrameCap(before, RobloxSettingsPath)))
        {
            Store.State.FrameCapUndoWaits = true;
            Store.SaveState();
            return;
        }
        Store.State.FrameCap = null;
        Store.State.FrameCapUndoWaits = false;
        Store.SaveState();
    }

    // ---- Priorities ------------------------------------------------------------------------------

    /// <summary>
    /// One step above normal and never slowed to save power. Not High: that could starve the sound
    /// and input Roblox itself depends on. A process already higher stays where it is.
    /// </summary>
    public static ProcessTuning ForRoblox(ProcessTuning now) => now with
    {
        Priority = now.Priority is ProcessTuning.Normal or ProcessTuning.BelowNormal or ProcessTuning.Idle ? ProcessTuning.AboveNormal : now.Priority,
        ThrottleControl = now.ThrottleControl | ProcessTuning.ExecutionSpeed,
        ThrottleState = now.ThrottleState & ~ProcessTuning.ExecutionSpeed,
    };

    // 5 is normal. Where memory is scarce the programs that stepped back give theirs up first (1, very low).
    private static uint BackgroundMemoryPriority => PcProfile.Current.IsWeak ? 1u : 3u;

    /// <summary>One step below normal, first to give up memory, and marked as background work (EcoQoS). It keeps running.</summary>
    public static ProcessTuning ForBackground(ProcessTuning now) => now with
    {
        Priority = now.Priority is ProcessTuning.Normal or ProcessTuning.AboveNormal or ProcessTuning.High ? ProcessTuning.BelowNormal : now.Priority,
        MemoryPriority = now.MemoryPriority is { } memory ? Math.Min(memory, BackgroundMemoryPriority) : null,
        ThrottleControl = now.ThrottleControl | ProcessTuning.ExecutionSpeed,
        ThrottleState = now.ThrottleState | ProcessTuning.ExecutionSpeed,
    };

    /// <summary>Changes one process, remembering how it was; false when it refuses (logged, never insisted on).</summary>
    public static bool Tune(ProcessEntry process, bool isRoblox)
    {
        const string ident = "Optimizer::Tune";
        if (process.StartedAt is not { } started)
        {
            Logger.Info(ident, $"{process.Name} (PID {process.Pid}) can't be identified; leaving it alone");
            return false;
        }
        using var _ = Lock();
        Store.SaveState();
        if (Store.State.TunedProcesses.Any(t => Same(t, process)))
            return true;   // By the watcher this one took over from.
        if (Pc.ReadTuning(process, out string? problem) is not { } now)
        {
            Logger.Info(ident, $"{process.Name} (PID {process.Pid}) refused: {problem}; leaving it alone");
            return false;
        }
        var wanted = isRoblox ? ForRoblox(now) : ForBackground(now);
        if (wanted == now)
            return true;

        var undo = new TunedProcess
        {
            Pid = process.Pid, StartedAt = started, TunedAt = DateTime.UtcNow, Name = process.Name, IsRoblox = isRoblox,
            Priority = now.Priority, MemoryPriority = now.MemoryPriority, ThrottleControl = now.ThrottleControl, ThrottleState = now.ThrottleState,
        };
        // Started by a copy already told to step back, it was born below normal because of us: normal is where it belongs.
        if (!isRoblox && now.Priority == ProcessTuning.BelowNormal
            && Store.State.TunedProcesses.Any(t => t.Name.Equals(process.Name, StringComparison.OrdinalIgnoreCase) && t.TunedAt <= started
                                                   && t.Priority is not (ProcessTuning.BelowNormal or ProcessTuning.Idle)))
            undo.Priority = ProcessTuning.Normal;
        Store.State.TunedProcesses.Add(undo);
        if (!Store.SaveState())
        {
            Store.State.TunedProcesses.Remove(undo);
            return false;
        }
        if (Pc.WriteTuning(process, wanted, out problem))
        {
            Logger.Info(ident, $"{process.Name} (PID {process.Pid}) {(isRoblox ? "goes first" : "steps back")}");
            return true;
        }
        Logger.Info(ident, $"{process.Name} (PID {process.Pid}) refused: {problem}; leaving it alone");
        Store.State.TunedProcesses.RemoveAll(t => Same(t, process));
        Store.SaveState();
        return false;
    }

    /// <summary>Gives the changed programs that are still open their own priorities back.</summary>
    public static void RestoreTuned(Func<TunedProcess, bool>? which = null)
    {
        using var _ = Lock();
        Store.SaveState();
        var undo = Store.State.TunedProcesses.Where(t => which?.Invoke(t) != false).ToList();
        if (undo.Count == 0)
            return;
        foreach (var tuned in undo)
        {
            // Closed since: its priorities went with it.
            if (Pc.Processes(tuned.Name).FirstOrDefault(p => Same(tuned, p)) is not { } process)
                continue;
            var before = new ProcessTuning(tuned.Priority, tuned.MemoryPriority, tuned.ThrottleControl, tuned.ThrottleState);
            Logger.Info("Optimizer::RestoreTuned", Pc.WriteTuning(process, before, out string? problem)
                ? $"{tuned.Name} (PID {tuned.Pid}) is back to normal"
                : $"{tuned.Name} (PID {tuned.Pid}): {problem}");
        }
        Store.State.TunedProcesses.RemoveAll(undo.Contains);
        Store.SaveState();
    }

    private static bool Same(TunedProcess tuned, ProcessEntry process) =>
        tuned.Pid == process.Pid && process.StartedAt is { } started && Math.Abs((started - tuned.StartedAt).TotalSeconds) < 1;

    // ---- Graphics card ---------------------------------------------------------------------------

    /// <summary>
    /// Asks Windows to run these .exe files on the fast graphics card, the way its own Graphics
    /// settings page does. Called before each launch, as every Roblox version has a path of its own;
    /// entries for versions that are gone are taken out again.
    /// </summary>
    public static void PreferFastGpu(IEnumerable<string> executables)
    {
        using var _ = Lock();
        Store.SaveState();
        RestoreGpuPreferences(exe => !File.Exists(exe));
        foreach (string exe in executables.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string? now = Pc.ReadGpuPreference(exe);
            string wanted = WithFastGpu(now);
            if (now == wanted)
                continue;
            if (!Pc.GpuPreferencesKeyExists)
                Store.State.CreatedGpuPreferencesKey = true;
            // Chosen again in Windows since the last launch: that newer choice is what to come back to.
            Store.State.GpuPreferences[exe] = new ValueUndo { Before = now, After = wanted };
            if (!Store.SaveState())
            {
                Store.State.GpuPreferences.Remove(exe);
                return;
            }
            if (Pc.WriteGpuPreference(exe, wanted))
            {
                Logger.Info("Optimizer::PreferFastGpu", $"{exe} asks for the fast graphics card");
                continue;
            }
            Store.State.GpuPreferences.Remove(exe);
            Store.SaveState();
        }
    }

    /// <summary>"GpuPreference=2;" in the value, whatever else it holds (Auto HDR…) untouched.</summary>
    public static string WithFastGpu(string? value)
    {
        var parts = (value ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
        int at = parts.FindIndex(p => p.StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase));
        if (at >= 0)
            parts[at] = "GpuPreference=2";
        else
            parts.Add("GpuPreference=2");
        return string.Join(';', parts) + ";";
    }

    public static void RestoreGpuPreferences(Func<string, bool>? which = null)
    {
        using var _ = Lock();
        Store.SaveState();
        var undo = Store.State.GpuPreferences.Where(p => which?.Invoke(p.Key) != false).ToList();
        if (undo.Count == 0)
            return;
        foreach (var (exe, value) in undo)
        {
            // Changed in Windows' settings since: that's the user's.
            if (Pc.ReadGpuPreference(exe) == value.After && !Pc.WriteGpuPreference(exe, value.Before))
                continue;
            Store.State.GpuPreferences.Remove(exe);
        }
        if (Store.State.GpuPreferences.Count == 0 && Store.State.CreatedGpuPreferencesKey)
        {
            Pc.RemoveEmptyGpuPreferencesKey();
            Store.State.CreatedGpuPreferencesKey = false;
        }
        Store.SaveState();
    }

    // ---- Launching, recovering, undoing ----------------------------------------------------------

    /// <summary>Just before the player starts.</summary>
    public static void BeforeLaunch(params string[] executables)
    {
        try
        {
            if (WindowsOptimizerSystem.StandUp())
                Logger.Info("Optimizer::BeforeLaunch", "Started below normal priority; back to normal so Roblox doesn't inherit it");
            if (Store.Settings.Optimizer.PreferFastGpu && PcProfile.Current.HasTwoGpus)
                PreferFastGpu(executables);
        }
        catch (Exception ex)
        {
            Logger.Warn("Optimizer::BeforeLaunch", ex.Message);   // Never a reason not to play.
        }
    }

    /// <summary>
    /// At every start: if the last game's changes are still in place with nobody left to undo them
    /// (Blox Code crashed, or the PC went off mid-game), undo them now.
    /// </summary>
    /// <param name="watched">Whether another Blox Code is looking after a game now; asked of Windows when left out.</param>
    public static void Recover(bool? watched = null)
    {
        try
        {
            if (Store.State.FrameCapUndoWaits)
                RestoreFrameCap();
            if (Store.State is { PowerPlan: null, PowerMode: null, LowResolution: false, TunedProcesses.Count: 0 })
                return;
            if (watched ?? ActivityWatcher.IsRunning)
                return;
            var players = Pc.Processes(PlayerProcess);
            // Still playing: the next launch, or the next start after the game, takes care of it.
            if (players.Count > 0 && (Pc.WindowOwners() is not { } owners || players.Any(p => owners.Contains(p.Pid))))
                return;
            Logger.Info("Optimizer::Recover", "Undoing what the last game left changed");
            RestorePlayChanges();
        }
        catch (Exception ex)
        {
            Logger.Warn("Optimizer::Recover", ex.Message);
        }
    }

    /// <summary>What only lasts while a game is open: the resolution, the power plan and other programs' priorities.</summary>
    public static void RestorePlayChanges()
    {
        RestoreResolution();
        RestorePowerPlan();
        RestoreTuned();
    }

    /// <summary>
    /// "Undo everything": the options off, Fast Flags, power plan, priorities and graphics card
    /// choices as they were. The list of programs is kept, switched off. Returns how many Fast Flags
    /// stayed because the user has changed them since.
    /// </summary>
    public static int UndoEverything()
    {
        // The options first: whoever is watching Roblox must not apply them again.
        Store.Settings.Optimizer = new OptimizerSettings
        {
            QuietWhilePlaying = Store.Settings.Optimizer.QuietWhilePlaying,
            BackgroundApps = Store.Settings.Optimizer.BackgroundApps,
        };
        int kept = OptimizePlan.UndoFlags();
        RestoreSystem();
        return kept;
    }

    /// <summary>Everything outside Blox Code's own folder (also when uninstalling, where the rest is deleted anyway).</summary>
    public static void RestoreSystem()
    {
        RestorePlayChanges();
        RestoreGpuPreferences();
        RestoreFrameCap();
    }

    public static bool HasSomethingToUndo =>
        Store.Settings.Optimizer is { PrioritizeRoblox: true } or { CloseHiddenRoblox: true } or { PreferFastGpu: true } or { BestPowerPlan: true } or { CalmBackgroundApps: true } or { PlayResolution: not null }
        || Store.State.OptimizedFlags.Count > 0 || Store.State.GpuPreferences.Count > 0 || Store.State.TunedProcesses.Count > 0
        || Store.State is not { PowerPlan: null, PowerMode: null, FrameCap: null, LowResolution: false };

    // ---- Blox Code itself ------------------------------------------------------------------------

    /// <summary>Blox Code has stepped back: it checks on Roblox less often.</summary>
    public static bool IsQuiet { get; private set; }

    /// <summary>A weak PC shouldn't download the next Roblox during a game: it waits until the game is closed.</summary>
    public static bool DownloadsWait => Store.Settings.Optimizer.QuietWhilePlaying && PcProfile.Current.IsWeak;

    public static void StepBack()
    {
        if (IsQuiet || !Store.Settings.Optimizer.QuietWhilePlaying)
            return;
        IsQuiet = true;
        RobloxLog.PollInterval = TimeSpan.FromSeconds(1.5);
        try { WindowsOptimizerSystem.StepBack(); }
        catch (Exception ex) { Logger.Warn("Optimizer::StepBack", ex.Message); }
        Logger.Info("Optimizer::StepBack", "Blox Code steps back while Roblox runs");
    }
}

/// <summary>Which programs may be told to step back or close. Anything Windows or its security depends on never is.</summary>
public static class BackgroundPrograms
{
    private static readonly HashSet<string> Never = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "dwm", "csrss", "wininit", "winlogon", "services", "lsass", "smss", "svchost", "system", "registry", "idle",
        "sihost", "ctfmon", "fontdrvhost", "audiodg", "taskmgr", "runtimebroker", "startmenuexperiencehost", "searchhost", "shellexperiencehost",
        "textinputhost", "applicationframehost", "systemsettings", "securityhealthsystray", "securityhealthservice", "msmpeng", "nissrv", "smartscreen",
        "bloxcode",
    };

    // Security programs, by the folder their makers install them in.
    private static readonly string[] SecurityFolders =
    {
        "Windows Defender", "Microsoft Security Client", "Avast", "AVG", "Avira", "Bitdefender", "ESET", "Kaspersky", "Malwarebytes", "McAfee",
        "Norton", "Symantec", "Panda Security", "Sophos", "Trend Micro", "F-Secure", "Comodo", "Webroot",
    };

    /// <summary>A path that can't be read belongs to something running above us: also no.</summary>
    public static bool IsAllowed(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        string name = Path.GetFileNameWithoutExtension(path);
        // Roblox, its crash handler and its installer have their own rules (Optimizer), not this list's.
        if (Never.Contains(name) || name.StartsWith("Roblox", StringComparison.OrdinalIgnoreCase))
            return false;
        string windows = Path.TrimEndingDirectorySeparator(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) + Path.DirectorySeparatorChar;
        if (path.StartsWith(windows, StringComparison.OrdinalIgnoreCase))
            return false;
        return !path.Split('\\', '/').SkipLast(1).Any(folder => SecurityFolders.Any(s => folder.StartsWith(s, StringComparison.OrdinalIgnoreCase)));
    }
}

/// <summary>
/// One stretch of playing, driven by the watcher every few seconds. It goes by processes and their
/// windows only: Roblox can stay in the tray for hours after a game, and the power plan and the
/// other programs shouldn't wait for that.
/// </summary>
public sealed class PlaySession(DateTime launchedAt)
{
    /// <summary>Roblox takes its time to show a window; until then a missing one means nothing.</summary>
    public static readonly TimeSpan Starting = TimeSpan.FromSeconds(90);
    /// <summary>No window for this long means the game was closed (not just switching to another place).</summary>
    public static readonly TimeSpan Closed = TimeSpan.FromSeconds(10);
    /// <summary>How long a player must have had no window before it counts as left in the tray.</summary>
    public static readonly TimeSpan LeftHidden = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan AskedNicely = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LookForPrograms = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SampleEvery = TimeSpan.FromSeconds(5);

    /// <summary>How the PC is doing, given the players' process IDs. Left out in most tests.</summary>
    public Func<IEnumerable<int>, SessionSample?>? Probe { get; init; }

    private SessionTally? _tally;
    private DateTime _sampledAt;
    private static readonly TimeSpan Settling = TimeSpan.FromSeconds(15);
    private string? _resolution;
    private DateTime _resolutionAt;
    private bool _resolutionWorks;
    private DateTime? _lastWindow;
    private bool _powerApplied, _onBattery, _calm;
    private DateTime _programsAt;
    // Processes already dealt with (or that refused): each is tried once.
    private readonly HashSet<ProcessEntry> _players = new(), _programs = new(), _gaveUp = new();
    private readonly Dictionary<ProcessEntry, DateTime> _hiddenSince = new(), _askedAt = new();

    public bool IsPlaying { get; private set; }

    public void Tick(DateTime now, OptimizerSettings options)
    {
        var players = Optimizer.Pc.Processes(Optimizer.PlayerProcess);
        IReadOnlySet<int>? owners = players.Count == 0 ? new HashSet<int>() : Optimizer.Pc.WindowOwners();
        if (owners is null)
            return;   // Windows didn't say: change nothing on a guess.

        bool window = players.Any(p => owners.Contains(p.Pid));
        if (window)
            _lastWindow = now;
        IsPlaying = window
            || players.Count > 0 && (_lastWindow is { } last ? IsPlaying && now - last < Closed : now - launchedAt < Starting);

        if (IsPlaying)
        {
            Power(options);
            if (window)
            {
                Resolution(options, now);
                Sample(now, players.Where(p => owners.Contains(p.Pid)).Select(p => p.Pid));
            }
            Players(options, players.Where(p => owners.Contains(p.Pid) || _lastWindow is null));
            Programs(options, now);
        }
        else
        {
            Stop();
        }
        Hidden(options, now, players, owners);
    }

    /// <summary>The game is closed: put back what only lasted while it ran.</summary>
    public void Stop()
    {
        if (_powerApplied || _players.Count > 0 || _calm || _resolution is not null)
            Optimizer.RestorePlayChanges();
        _powerApplied = _calm = false;
        _resolution = null;
        if (_tally?.Report() is { } report)
        {
            Store.State.LastSession = report;
            Store.SaveState();
        }
        _tally = null;
        _players.Clear();
        _programs.Clear();
        _programsAt = default;
    }

    /// <summary>
    /// Once per game: a resolution the user picks in the middle of one stays. Windows takes the size
    /// back when the process that chose it ends, so after taking over from another watcher it is
    /// looked at again until that one has surely gone.
    /// </summary>
    private void Resolution(OptimizerSettings options, DateTime now)
    {
        if (options.PlayResolution != _resolution)
        {
            if (_resolution is not null)
                Optimizer.RestoreResolution();
            _resolution = options.PlayResolution;
            _resolutionAt = now;
            if (_resolution is not null)
                _resolutionWorks = Optimizer.ApplyResolution(_resolution) || Optimizer.Pc.CurrentDisplayMode()?.Size == _resolution;
        }
        else if (_resolution is not null && _resolutionWorks && now - _resolutionAt < Settling)
        {
            Optimizer.ApplyResolution(_resolution);
        }
    }

    private void Sample(DateTime now, IEnumerable<int> players)
    {
        if (Probe is null || now - _sampledAt < SampleEvery)
            return;
        _sampledAt = now;
        _tally ??= new SessionTally(now);
        if (Probe(players) is { } sample)
            _tally.Add(sample, now);
    }

    private void Power(OptimizerSettings options)
    {
        if (options.BestPowerPlan)
        {
            // Once per game, and again when the charger goes in or out. Not every time: a plan the
            // user picks in the middle of a game stays.
            bool battery = Optimizer.Pc.OnBattery;
            if (_powerApplied && battery == _onBattery)
                return;
            _powerApplied = true;
            _onBattery = battery;
            Optimizer.ApplyPowerPlan();
        }
        else if (_powerApplied)
        {
            _powerApplied = false;
            Optimizer.RestorePowerPlan();
        }
    }

    private void Players(OptimizerSettings options, IEnumerable<ProcessEntry> players)
    {
        if (options.PrioritizeRoblox)
        {
            foreach (var player in players)
                if (_players.Add(player))
                    Optimizer.Tune(player, isRoblox: true);
        }
        else if (_players.Count > 0)
        {
            _players.Clear();
            Optimizer.RestoreTuned(t => t.IsRoblox);
        }
    }

    private void Programs(OptimizerSettings options, DateTime now)
    {
        if (!options.CalmBackgroundApps)
        {
            if (_calm)
            {
                _calm = false;
                _programs.Clear();
                Optimizer.RestoreTuned(t => !t.IsRoblox);
            }
            return;
        }
        if (_calm && now - _programsAt < LookForPrograms)
            return;
        _calm = true;
        _programsAt = now;
        foreach (var app in options.BackgroundApps)
            foreach (var process in Optimizer.Pc.Processes(app.ProcessName))
            {
                if (!_programs.Add(process) || !BackgroundPrograms.IsAllowed(Optimizer.Pc.PathOf(process)))
                    continue;
                if (app.Close)
                {
                    // Like its own X button: it may ask to save, or stay open. That's its decision.
                    Logger.Info("PlaySession::Programs", $"Asking {process.Name} (PID {process.Pid}) to close");
                    Optimizer.Pc.AskToClose(process, hidden: false);
                }
                else
                {
                    Optimizer.Tune(process, isRoblox: false);
                }
            }
    }

    /// <summary>
    /// The players that were left without a window: none while any player has one, none while one is
    /// still starting (it may be handing a game over to the hidden copy), none that can't be dated.
    /// </summary>
    public IReadOnlyList<ProcessEntry> LeftBehind(DateTime now, IReadOnlyList<ProcessEntry> players, IReadOnlySet<int> owners)
    {
        foreach (var gone in _hiddenSince.Keys.Where(p => !players.Contains(p)).ToList())
            _hiddenSince.Remove(gone);
        if (now - launchedAt < Starting || players.Any(p => owners.Contains(p.Pid) || p.StartedAt is not { } started || now - started < Starting))
        {
            _hiddenSince.Clear();
            _askedAt.Clear();
            return Array.Empty<ProcessEntry>();
        }
        foreach (var player in players)
            _hiddenSince.TryAdd(player, now);
        return players.Where(p => now - _hiddenSince[p] >= LeftHidden).ToList();
    }

    private void Hidden(OptimizerSettings options, DateTime now, IReadOnlyList<ProcessEntry> players, IReadOnlySet<int> owners)
    {
        const string ident = "PlaySession::Hidden";
        if (!options.CloseHiddenRoblox)
        {
            _hiddenSince.Clear();
            _askedAt.Clear();
            return;
        }
        foreach (var player in LeftBehind(now, players, owners))
        {
            if (_gaveUp.Contains(player))
                continue;
            if (!_askedAt.TryGetValue(player, out var asked))
            {
                _askedAt[player] = now;
                Logger.Info(ident, $"Asking the hidden Roblox (PID {player.Pid}) to close");
                Optimizer.Pc.AskToClose(player, hidden: true);
            }
            else if (now - asked >= AskedNicely)
            {
                // Looked at again at the very last moment: a window may have opened since.
                if (Optimizer.Pc.WindowOwners() is not { } latest || latest.Contains(player.Pid))
                    return;
                _gaveUp.Add(player);
                Logger.Info(ident, Optimizer.Pc.End(player, out string? problem)
                    ? $"Closed the hidden Roblox (PID {player.Pid})"
                    : $"The hidden Roblox (PID {player.Pid}) refused: {problem}; leaving it alone");
            }
        }
    }
}
