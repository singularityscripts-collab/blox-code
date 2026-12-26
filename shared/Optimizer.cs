namespace BloxCode.Core;

// ---- What the user chose (Settings.json) ---------------------------------------------------------

/// <summary>
/// The Optimize page's options. Only the first is on by default: it concerns Blox Code itself.
/// Everything that touches Roblox, Windows or other programs waits for the user to turn it on.
/// </summary>
public sealed class OptimizerSettings
{
    /// <summary>While a game runs, Blox Code itself steps back: low priority, less memory, fewer wake-ups.</summary>
    public bool QuietWhilePlaying { get; set; } = true;
    /// <summary>Roblox gets the processor before other programs, and Windows never slows it down to save power.</summary>
    public bool PrioritizeRoblox { get; set; }
    /// <summary>Close the copy of Roblox that stays in the tray, with no window, after a game.</summary>
    public bool CloseHiddenRoblox { get; set; }
    /// <summary>On PCs with two graphics cards, ask Windows to run Roblox on the fast one.</summary>
    public bool PreferFastGpu { get; set; }
    /// <summary>The high performance power plan while Roblox is open and the PC is plugged in.</summary>
    public bool BestPowerPlan { get; set; }
    /// <summary>The screen's resolution while a game is open ("1280x720"); null leaves it alone.</summary>
    public string? PlayResolution { get; set; }
    /// <summary>Whether <see cref="BackgroundApps"/> is acted on while playing.</summary>
    public bool CalmBackgroundApps { get; set; }
    public List<BackgroundApp> BackgroundApps { get; set; } = new();

    /// <summary>Anything that has to happen while Roblox runs, so somebody has to be watching it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NeedsWatcher => PrioritizeRoblox || CloseHiddenRoblox || BestPowerPlan || PlayResolution is not null || (CalmBackgroundApps && BackgroundApps.Count > 0);
}

/// <summary>A program the user picked to step back (or be asked to close) while playing, matched by its .exe name.</summary>
public sealed class BackgroundApp
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    /// <summary>Ask it to close, as its X button would, instead of lowering its priority. Never forced.</summary>
    public bool Close { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string ProcessName => System.IO.Path.GetFileNameWithoutExtension(Path.Replace('\\', '/'));
}

// ---- What has to be put back (State.json) --------------------------------------------------------

/// <summary>The power plan in use before Blox Code switched it, and the one it switched to.</summary>
public sealed class PowerPlanUndo
{
    public Guid Previous { get; set; }
    public Guid Applied { get; set; }
}

/// <summary>A running program whose priorities were changed, with the values it had. Pid and start time together identify it.</summary>
public sealed class TunedProcess
{
    public int Pid { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime TunedAt { get; set; }
    public string Name { get; set; } = "";
    public bool IsRoblox { get; set; }
    public uint Priority { get; set; }
    public uint? MemoryPriority { get; set; }
    public uint ThrottleControl { get; set; }
    public uint ThrottleState { get; set; }
}

/// <summary>A value replaced by Blox Code: what it was (null = it didn't exist) and what it became (null = removed).</summary>
public sealed class ValueUndo
{
    public string? Before { get; set; }
    public string? After { get; set; }
}

// ---- What this PC is -----------------------------------------------------------------------------

/// <summary>The few facts the choices depend on.</summary>
public sealed record PcProfile(GpuInfo? Gpu, bool HasTwoGpus, int Threads, long RamBytes)
{
    private static readonly Lazy<PcProfile> Detected = new(() => new PcProfile(
        GraphicsAdvisor.Gpu,
        GraphicsAdvisor.All.Any(g => g.IsIntegrated) && GraphicsAdvisor.All.Any(g => !g.IsIntegrated),
        Environment.ProcessorCount,
        GC.GetGCMemoryInfo().TotalAvailableMemoryBytes));

    public static PcProfile Current => Detected.Value;

    /// <summary>Few threads or little memory: whatever runs beside the game is felt in it.</summary>
    public bool IsWeak => Threads <= 4 || RamBytes < 9L << 30;
}

// ---- Optimize for this PC ------------------------------------------------------------------------

/// <summary>One line of the "Optimize for this PC" preview: applied only if it stays ticked.</summary>
/// <param name="Selected">Ticked to begin with. Never for changes outside Roblox: those the user ticks.</param>
/// <param name="OutsideRoblox">Changes Windows rather than Roblox or Blox Code; labelled as such.</param>
public sealed record PlanItem(string Id, string Title, string Detail, bool Selected, bool OutsideRoblox, Action Apply);

/// <summary>What the user wants out of the PC. Recommended never makes Roblox ugly on a PC that can do better.</summary>
public enum OptimizeGoal { Recommended, MaxFps, Potato, Battery }

/// <summary>What only the Windows app knows about this PC, for the plan.</summary>
/// <param name="FrameCap">Roblox's frame rate limit now (-1 = its default); null when it can't be changed at the moment.</param>
/// <param name="SetFrameCap">Changes it, remembering the old value.</param>
/// <param name="Heavy">Open programs using a lot of memory that could be quieted.</param>
public sealed record PlanExtras(int? FrameCap, int? RefreshHz, Action<int> SetFrameCap, IReadOnlyList<BackgroundApp> Heavy);

/// <summary>
/// What one click would change on a given PC, given what is already set. For Roblox itself it only
/// uses Fast Flags on Roblox's allowlist and the frame limit from Roblox's own settings menu.
/// </summary>
public static class OptimizePlan
{
    /// <summary>The limits in Roblox's own menu; -1 is its default.</summary>
    public static readonly int[] FrameCaps = { -1, 30, 60, 120, 144, 240 };

    public static List<PlanItem> For(PcProfile pc, OptimizeGoal goal = OptimizeGoal.Recommended, PlanExtras? extras = null) =>
        goal == OptimizeGoal.Recommended ? Recommended(pc) : Aggressive(pc, goal, extras);

    private static List<PlanItem> Aggressive(PcProfile pc, OptimizeGoal goal, PlanExtras? extras)
    {
        var options = Store.Settings.Optimizer;
        var items = new List<PlanItem>();
        bool battery = goal == OptimizeGoal.Battery;

        var preset = battery ? GraphicsPreset.Lowest : GraphicsPreset.Potato;
        var current = FastFlagPresets.CurrentGraphicsPreset;
        if (current != preset && current != GraphicsPreset.Potato)
            items.Add(new("graphics", L.F($"{GraphicsPresetText.Name(preset)} graphics preset"), GraphicsPresetText.Describe(preset), true, false, () => FastFlagPresets.ApplyGraphicsPreset(preset)));
        if (!FastFlagPresets.PauseLighting)
            items.Add(new("lighting", L.T("Pause lighting updates"), L.T("Less work per frame. Light and shadows from moving things stop updating, so untick it if a game looks wrong."),
                true, false, () => FastFlagPresets.PauseLighting = true));
        if (!FastFlagPresets.PlainSky)
            items.Add(new("sky", L.T("Plain gray sky"), L.T("Doesn't draw the skybox. It looks dull, and saves a little on every frame."),
                true, false, () => FastFlagPresets.PlainSky = true));

        if (extras?.FrameCap is { } cap)
        {
            if (battery && cap != 30)
                items.Add(new("cap", L.T("FPS limit at 30"), L.T("Half the frames is close to half the work: less heat, and the battery lasts longer. The same setting as in Roblox's menu."),
                    true, false, () => extras.SetFrameCap(30)));
            // As much as the screen can show: more would only heat the PC.
            int screen = FrameCaps.FirstOrDefault(c => c >= (extras.RefreshHz ?? 60) - 1, 240) is var c and > 30 ? c : 60;
            if (!battery && cap < screen)
                items.Add(new("cap", L.F($"FPS limit at {screen}"), L.F($"All your screen can show ({extras.RefreshHz ?? 60} Hz). Roblox's default can be lower. The same setting as in Roblox's menu."),
                    true, false, () => extras.SetFrameCap(screen)));
        }

        if (battery)
        {
            if (options.PrioritizeRoblox)
                items.Add(new("priority", L.T("No extra priority for Roblox"), L.T("Lets Windows slow things down to save power."), true, false, () => Store.Settings.Optimizer.PrioritizeRoblox = false));
            return items;
        }
        if (!options.PrioritizeRoblox)
            items.Add(new("priority", L.T("Roblox first in line for the processor"), L.T("Fewer hitches when something else is busy. Changes nothing when the PC is idle."),
                true, false, () => Store.Settings.Optimizer.PrioritizeRoblox = true));
        if (goal == OptimizeGoal.Potato)
        {
            if (!options.CloseHiddenRoblox)
                items.Add(new("hidden", L.T("Close the hidden Roblox after playing"), L.T("Frees the memory of the copy left in the tray. Roblox takes a little longer to open next time, and won't notify you from the tray."),
                    true, false, () => Store.Settings.Optimizer.CloseHiddenRoblox = true));
            foreach (var app in extras?.Heavy ?? Array.Empty<BackgroundApp>())
                items.Add(new("quiet:" + app.ProcessName, L.F($"Quiet {app.Name} while you play"), L.T("It uses a lot of memory. It keeps running, but gives way to Roblox and goes back to normal after."), false, true, () =>
                {
                    Store.Settings.Optimizer.BackgroundApps.Add(app);
                    Store.Settings.Optimizer.CalmBackgroundApps = true;
                }));
        }
        if (pc.HasTwoGpus && !options.PreferFastGpu)
            items.Add(new("gpu", L.T("Run Roblox on the fast graphics card"), L.T("This PC has two. Sets the same per-app choice as Windows' Graphics settings."),
                false, true, () => Store.Settings.Optimizer.PreferFastGpu = true));
        if (!options.BestPowerPlan)
            items.Add(new("power", L.T("High performance power plan while you play"), L.T("Only when plugged in; your plan comes back when Roblox closes."),
                false, true, () => Store.Settings.Optimizer.BestPowerPlan = true));
        return items;
    }

    private static List<PlanItem> Recommended(PcProfile pc)
    {
        var options = Store.Settings.Optimizer;
        var items = new List<PlanItem>();

        // Graphics first: on a weak card it is worth more than everything else together. A stronger
        // card is left alone, and so is a preset that is already as light as the suggested one.
        if (pc.Gpu is { } gpu && GraphicsAdvisor.Recommend(gpu) is var preset and (GraphicsPreset.Lowest or GraphicsPreset.Low))
        {
            var current = FastFlagPresets.CurrentGraphicsPreset;
            if (current != preset && current is not (GraphicsPreset.Lowest or GraphicsPreset.Potato))
                items.Add(new("graphics", L.F($"{GraphicsPresetText.Name(preset)} graphics preset"), L.F($"For {gpu.Name}. {GraphicsPresetText.Describe(preset)}"),
                    true, false, () => FastFlagPresets.ApplyGraphicsPreset(preset)));
            if (preset == GraphicsPreset.Lowest)
            {
                if (!FastFlagPresets.PauseLighting)
                    items.Add(new("lighting", L.T("Pause lighting updates"), L.T("Less work per frame. Light and shadows from moving things stop updating, so untick it if a game looks wrong."),
                        true, false, () => FastFlagPresets.PauseLighting = true));
                if (!FastFlagPresets.PlainSky)
                    items.Add(new("sky", L.T("Plain gray sky"), L.T("Doesn't draw the skybox. A small saving that you will notice, so it starts unticked."),
                        false, false, () => FastFlagPresets.PlainSky = true));
            }
        }

        if (!options.PrioritizeRoblox)
            items.Add(new("priority", L.T("Roblox first in line for the processor"), L.T("Fewer hitches when something else is busy. Changes nothing when the PC is idle."),
                true, false, () => Store.Settings.Optimizer.PrioritizeRoblox = true));
        if (pc.IsWeak && !options.CloseHiddenRoblox)
            items.Add(new("hidden", L.T("Close the hidden Roblox after playing"), L.T("Frees the memory of the copy left in the tray. Roblox takes a little longer to open next time, and won't notify you from the tray."),
                false, false, () => Store.Settings.Optimizer.CloseHiddenRoblox = true));
        if (pc.HasTwoGpus && !options.PreferFastGpu)
            items.Add(new("gpu", L.T("Run Roblox on the fast graphics card"), L.T("This PC has two. Sets the same per-app choice as Windows' Graphics settings."),
                false, true, () => Store.Settings.Optimizer.PreferFastGpu = true));
        if (!options.BestPowerPlan)
            items.Add(new("power", L.T("High performance power plan while you play"), L.T("Only when plugged in; your plan comes back when Roblox closes."),
                false, true, () => Store.Settings.Optimizer.BestPowerPlan = true));
        return items;
    }

    /// <summary>
    /// Applies the ticked items, first noting every Fast Flag's previous value. A second round keeps
    /// the values from before the first, so undoing always leads back to where the user started.
    /// </summary>
    public static bool Apply(IEnumerable<PlanItem> items)
    {
        var before = new Dictionary<string, string>(Store.Settings.FastFlags);
        var undoBefore = new Dictionary<string, ValueUndo>(Store.State.OptimizedFlags);
        string optionsBefore = System.Text.Json.JsonSerializer.Serialize(Store.Settings.Optimizer);
        foreach (var item in items)
        {
            Logger.Info("OptimizePlan::Apply", item.Title);
            item.Apply();
        }

        var after = Store.Settings.FastFlags;
        foreach (string flag in before.Keys.Union(after.Keys).ToList())
        {
            string? was = before.GetValueOrDefault(flag), now = after.GetValueOrDefault(flag);
            if (was == now)
                continue;
            bool ours = Store.State.OptimizedFlags.TryGetValue(flag, out var earlier) && earlier.After == was;
            Store.State.OptimizedFlags[flag] = new ValueUndo { Before = ours ? earlier!.Before : was, After = now };
        }
        // The way back is on disk before the change is.
        if (!Store.SaveState())
        {
            Store.Settings.FastFlags = before;
            Store.Settings.Optimizer = System.Text.Json.JsonSerializer.Deserialize<OptimizerSettings>(optionsBefore)!;
            Store.State.OptimizedFlags = undoBefore;
            return false;
        }
        Store.SaveSettings();
        return true;
    }

    /// <summary>Puts back the Fast Flags <see cref="Apply"/> changed. One changed again since is the user's own choice and stays; returns how many did.</summary>
    public static int UndoFlags()
    {
        int kept = 0;
        foreach (var (flag, undo) in Store.State.OptimizedFlags.ToList())
        {
            if (FastFlagPresets.Get(flag) == undo.After)
                FastFlagPresets.Set(flag, undo.Before);
            else if (FastFlagPresets.Get(flag) != undo.Before)
                kept++;
        }
        Store.SaveSettings();
        Store.State.OptimizedFlags = new();
        Store.SaveState();
        return kept;
    }
}

// ---- What holds this PC back ---------------------------------------------------------------------

/// <summary>What was measured, null where it couldn't be. Gathering is Windows' part (PcInspector); judging is here.</summary>
public sealed record PcFacts
{
    public long? RamTotal { get; init; }
    public long? RamAvailable { get; init; }
    public bool? OnBattery { get; init; }
    public bool? BatterySaver { get; init; }
    public bool? PowerSaverPlan { get; init; }
    public MemorySticks? Memory { get; init; }
    public GpuInfo? Gpu { get; init; }
    public DateTime? GpuDriverDate { get; init; }
    public long? DiskFree { get; init; }
    public bool? HardDisk { get; init; }
    public int RobloxWindows { get; init; }
    public int HiddenRoblox { get; init; }
    public long HiddenRobloxBytes { get; init; }
    public bool? BackgroundRecording { get; init; }
    public bool? GameModeOff { get; init; }
    public bool? RobloxStartsWithWindows { get; init; }
    public int? RefreshHz { get; init; }
    public int? MaxRefreshHz { get; init; }
    /// <summary>0–1, sampled while no game was open.</summary>
    public double? CpuBusy { get; init; }
    /// <summary>The speed Windows lets the processor reach now, as a part (0–1) of its maximum.</summary>
    public double? CpuLimit { get; init; }
    public IReadOnlyList<(string Name, long Bytes)> HeavyPrograms { get; init; } = Array.Empty<(string, long)>();
    public DateTime Now { get; init; } = DateTime.Now;
}

public enum FindingLevel { Important, Tip }

/// <param name="Link">A Windows Settings page (ms-settings:…) where it can be changed, or null.</param>
public sealed record Finding(string Id, FindingLevel Level, string Title, string Suggestion, string? Link = null, string? LinkLabel = null);

/// <summary>Turns measurements into plain advice. Changes nothing.</summary>
public static class PcCheck
{
    public static List<Finding> Evaluate(PcFacts f)
    {
        var found = new List<Finding>();
        void Important(string id, string title, string text, string? link = null, string? label = null) => found.Add(new(id, FindingLevel.Important, title, text, link, label));
        void Tip(string id, string title, string text, string? link = null, string? label = null) => found.Add(new(id, FindingLevel.Tip, title, text, link, label));

        if (f.OnBattery == true)
            Important("battery", L.T("Running on battery"), L.T("Laptops slow the processor and graphics down on battery. Plug in the charger to play."));
        if (f.BatterySaver == true)
            Important("saver", L.T("Battery saver is on"), L.T("It holds the whole PC back. Turn it off while you play."), "ms-settings:powersleep", L.T("Power settings"));
        if (f.PowerSaverPlan == true)
            Important("plan", L.T("The power saver plan is active"), L.T("It keeps the processor slow. Pick a balanced plan, or let Blox Code use the high performance one while you play."), "ms-settings:powersleep", L.T("Power settings"));
        if (f.CpuLimit is < 0.8)
            Important("limit", L.F($"Windows is holding the processor at {f.CpuLimit * 100:0}% of its speed"), L.T("Usually heat or the power plan. Clear the vents, keep the laptop on a hard surface, and check that the charger is the original one."));

        if (f.RamTotal is { } total && f.RamAvailable is { } free && (free < 3L << 29 || free < total / 5))
        {
            string heavy = f.HeavyPrograms.Count > 0
                ? L.F($" Using the most now: {string.Join(", ", f.HeavyPrograms.Take(3).Select(p => $"{p.Name} ({Gb(p.Bytes)})"))}.")
                : "";
            Important("ram", L.F($"Only {Gb(free)} of memory free"), L.T("When it runs out Windows moves memory to the disk and games stutter. Close what you don't need before playing.") + heavy);
        }
        if (f.CpuBusy is >= 0.4)
            Important("cpu", L.F($"The processor is already {f.CpuBusy * 100:0}% busy without a game"), L.T("Something is working in the background: an update, a scan, a browser tab. Let it finish or close it. Task Manager shows which one."));

        if (f.HiddenRoblox > 0)
            Tip("hidden", f.HiddenRoblox == 1 ? L.F($"A hidden Roblox is using {Gb(f.HiddenRobloxBytes)}") : L.F($"{f.HiddenRoblox} hidden copies of Roblox are using {Gb(f.HiddenRobloxBytes)}"),
                L.T("Roblox stays in the tray after you close it. Right-click its icon by the clock to quit, or turn on \"Close the hidden Roblox\" below."));
        if (f.RobloxStartsWithWindows == true)
            Tip("startup", L.T("Roblox opens together with Windows"), L.T("It waits hidden in the tray using memory, even on days you don't play. Turn it off in Windows' list of startup apps."), "ms-settings:startupapps", L.T("Startup apps"));
        if (f.RobloxWindows > 1)
            Tip("windows", L.F($"{f.RobloxWindows} Roblox windows are open"), L.T("Each one takes its own share of memory, processor and graphics. Close the ones you aren't playing."));
        if (f.BackgroundRecording == true)
            Important("recording", L.T("Windows is recording your games in the background"), L.T("Xbox says it likely costs performance on all but the fastest graphics cards. Turn off background recording."), "ms-settings:gaming-captures", L.T("Capture settings"));
        if (f.GameModeOff == true)
            Tip("gamemode", L.T("Windows Game Mode is off"), L.T("It keeps driver installs and restart notices away from a running game. It is on by default."), "ms-settings:gaming-gamemode", L.T("Game Mode"));
        if (f.RefreshHz is { } hz && f.MaxRefreshHz is { } max && max >= hz + 10)
            Tip("refresh", L.F($"The screen runs at {hz} Hz but can do {max} Hz"), L.T("A higher rate makes motion smoother if the PC keeps up."), "ms-settings:display-advanced", L.T("Display settings"));
        if (f.DiskFree is { } disk && disk < 10L << 30)
            Tip("disk", L.F($"Only {Gb(disk)} free on the disk"), L.T("Windows needs room for updates and for memory it moves out. \"Free up space\" in Settings clears old Roblox files."), "ms-settings:storagesense", L.T("Storage"));
        if (f.HardDisk == true)
            Tip("hdd", L.T("Roblox is on a hard disk"), L.T("Loading is slow and textures arrive late. An SSD is the upgrade you would feel most in the whole PC."));
        if (f.Gpu is { IsIntegrated: true } && f.Memory is { Installed: 1, Removable: true } memory)
            Tip("channel", L.T("One stick of memory feeds both processor and graphics"), L.F($"{f.Gpu.Name} has no memory of its own, and a single stick gives it half the bandwidth of a pair. ")
                + (memory.EmptySlots > 0 ? L.T("There is an empty slot: ") : L.T("If the PC has a second slot, ")) + L.T("a matching second stick usually helps games more than any setting."));
        if (f.GpuDriverDate is { } driver && f.Now - driver > TimeSpan.FromDays(730))
            Tip("driver", L.F($"The graphics driver is from {driver.Year}"), L.T("See if Windows Update or the PC maker's site has a newer one. For older chips this may already be the last."), "ms-settings:windowsupdate-optionalupdates", L.T("Optional updates"));

        return found.OrderBy(x => x.Level).ToList();
    }

    public static string Gb(long bytes) => bytes >= 1L << 30
        ? (bytes / (double)(1L << 30)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GB"
        : $"{bytes >> 20} MB";
}

/// <summary>The memory modules, read from the firmware's own table (SMBIOS, structure type 17).</summary>
/// <param name="Removable">The first module is a DIMM or SO-DIMM. Soldered memory is often several channels behind one entry, so it says nothing.</param>
public sealed record MemorySticks(int Installed, int EmptySlots, bool Removable)
{
    /// <param name="raw">What GetSystemFirmwareTable('RSMB') returns: an 8-byte header, then the structures.</param>
    public static MemorySticks? Parse(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < 8)
            return null;
        var table = raw[8..];
        int installed = 0, empty = 0;
        bool removable = false;
        while (table.Length >= 4)
        {
            int type = table[0], length = table[1];
            if (length < 4 || length > table.Length || type == 127)
                break;
            // Offset 0x0C is the size (0 = nothing in the slot), 0x0E the form factor (9 = DIMM, 13 = SO-DIMM).
            if (type == 17 && length > 0x0E)
            {
                if ((table[0x0C] | table[0x0D] << 8) == 0)
                    empty++;
                else if (installed++ == 0)
                    removable = table[0x0E] is 9 or 13;
            }
            // After the fixed part come its strings, closed by two zero bytes.
            int next = length;
            while (next + 1 < table.Length && (table[next] != 0 || table[next + 1] != 0))
                next++;
            if (next + 2 > table.Length)
                break;
            table = table[(next + 2)..];
        }
        return installed == 0 ? null : new MemorySticks(installed, empty, removable);
    }
}
