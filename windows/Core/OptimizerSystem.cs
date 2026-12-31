using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace BloxCode.Core;

/// <summary>A running program; StartedAt (UTC) is null when Windows won't say, and then nothing is done to it.</summary>
public sealed record ProcessEntry(int Pid, string Name, DateTime? StartedAt);

/// <summary>How Windows treats a process: priority class, memory priority (0–5) and power throttling, as the API returns them.</summary>
public sealed record ProcessTuning(uint Priority, uint? MemoryPriority, uint ThrottleControl, uint ThrottleState)
{
    public const uint Idle = 0x40, BelowNormal = 0x4000, Normal = 0x20, AboveNormal = 0x8000, High = 0x80, Realtime = 0x100;
    /// <summary>PROCESS_POWER_THROTTLING_EXECUTION_SPEED: in the control mask it says "decided here"; in the state mask, "slow down to save power".</summary>
    public const uint ExecutionSpeed = 1;
}

public sealed record PowerPlan(Guid Id, bool IsHighPerformance, bool IsPowerSaver);

/// <summary>A size the main screen can show, with the highest rate it does so at.</summary>
public sealed record DisplayMode(int Width, int Height, int Hz)
{
    public string Size => $"{Width}x{Height}";
}

/// <summary>
/// Everything the optimizer reads from or changes in Windows, behind one door: the real one, one
/// that refuses every change (sandboxed runs), and the tests' fakes.
/// </summary>
public interface IOptimizerSystem
{
    /// <summary>This session's processes with that name (no .exe).</summary>
    IReadOnlyList<ProcessEntry> Processes(string name);
    string? PathOf(ProcessEntry process);
    /// <summary>The process IDs that own a visible (or minimized) window; null when Windows didn't answer.</summary>
    IReadOnlySet<int>? WindowOwners();
    ProcessTuning? ReadTuning(ProcessEntry process, out string? problem);
    bool WriteTuning(ProcessEntry process, ProcessTuning tuning, out string? problem);
    /// <summary>Sends WM_CLOSE, what the X button does, to its windows (with <paramref name="hidden"/>, to the invisible ones too).</summary>
    void AskToClose(ProcessEntry process, bool hidden);
    /// <summary>Ends a process, as Task Manager's "End task" does.</summary>
    bool End(ProcessEntry process, out string? problem);

    bool OnBattery { get; }
    Guid? ActivePowerPlan();
    IReadOnlyList<PowerPlan> PowerPlans();
    bool SetPowerPlan(Guid plan);
    /// <summary>Windows' power mode (Settings → Power), a layer over the balanced plan; null when this Windows has none.</summary>
    Guid? PowerMode();
    bool SetPowerMode(Guid mode);

    DisplayMode? CurrentDisplayMode();
    /// <summary>One per size, the largest first.</summary>
    IReadOnlyList<DisplayMode> DisplayModes();
    /// <summary>For now only: Windows' settings keep the normal one, and null goes back to it.</summary>
    bool SetDisplayMode(DisplayMode? mode);

    bool GpuPreferencesKeyExists { get; }
    string? ReadGpuPreference(string exe);
    /// <summary>Null deletes the value.</summary>
    bool WriteGpuPreference(string exe, string? value);
    /// <summary>Removes the key if nothing is left in it.</summary>
    void RemoveEmptyGpuPreferencesKey();
}

/// <summary>
/// The real thing. Only documented calls, from outside the other process, on this user's own
/// session: priorities through SetPriorityClass and SetProcessInformation, power plans through
/// PowerSetActiveScheme, no administrator rights. A process that refuses its handle is left alone.
/// </summary>
/// <param name="currentUser">HKEY_CURRENT_USER, or a private registry file in the tests.</param>
public sealed class WindowsOptimizerSystem(RegistryKey? currentUser = null) : IOptimizerSystem
{
    // Where Windows' own Settings → Display → Graphics page keeps its per-app choices.
    private const string GpuPreferencesKey = @"Software\Microsoft\DirectX\UserGpuPreferences";

    private readonly RegistryKey _user = currentUser ?? Registry.CurrentUser;
    internal static readonly int Session = OwnSession();

    private static int OwnSession()
    {
        using var self = Process.GetCurrentProcess();
        return self.SessionId;
    }

    public IReadOnlyList<ProcessEntry> Processes(string name)
    {
        var found = new List<ProcessEntry>();
        foreach (var process in Process.GetProcessesByName(name))
            using (process)
            {
                try
                {
                    // Another user signed in on this PC: their windows can't be seen from here, nor are they ours to touch.
                    if (process.SessionId != Session)
                        continue;
                    DateTime? started = null;
                    try { started = process.StartTime.ToUniversalTime(); }
                    catch (System.ComponentModel.Win32Exception) { }
                    found.Add(new ProcessEntry(process.Id, name, started));
                }
                catch (InvalidOperationException) { }   // Ended meanwhile.
            }
        return found;
    }

    public string? PathOf(ProcessEntry process)
    {
        using var handle = Open(process, QueryLimitedInformation, out _);
        return handle is null ? null : PathOf(handle);
    }

    /// <summary>The program a process runs, or null when Windows doesn't say (it ended, or it's another person's).</summary>
    public static string? PathOf(int pid)
    {
        using var handle = OpenProcess(QueryLimitedInformation, false, pid);
        return handle.IsInvalid ? null : PathOf(handle);
    }

    private static string? PathOf(SafeProcessHandle handle)
    {
        var path = new StringBuilder(1024);
        int length = path.Capacity;
        return QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
    }

    public IReadOnlySet<int>? WindowOwners()
    {
        var owners = new HashSet<int>();
        // A minimized window, or one on another virtual desktop, still counts as visible.
        bool done = EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window) && GetWindowThreadProcessId(window, out int pid) != 0)
                owners.Add(pid);
            return true;
        }, IntPtr.Zero);
        return done && owners.Count > 0 ? owners : null;
    }

    public ProcessTuning? ReadTuning(ProcessEntry process, out string? problem)
    {
        using var handle = Open(process, QueryLimitedInformation, out problem);
        return handle is null ? null : Read(handle, out problem);
    }

    public bool WriteTuning(ProcessEntry process, ProcessTuning tuning, out string? problem)
    {
        using var handle = Open(process, QueryLimitedInformation | SetInformation, out problem);
        return handle is not null && Write(handle, tuning, out problem);
    }

    private static ProcessTuning? Read(SafeProcessHandle handle, out string? problem)
    {
        problem = null;
        uint priority = GetPriorityClass(handle);
        if (priority == 0)
        {
            problem = LastError();
            return null;
        }
        uint? memory = GetProcessInformation(handle, ProcessMemoryPriority, out uint m, sizeof(uint)) ? m : null;
        // Not answered (older Windows): nobody set it, so the system decides, which is what 0/0 says.
        var throttling = new PowerThrottling { Version = 1 };
        if (!GetProcessInformation(handle, ProcessPowerThrottling, ref throttling, Marshal.SizeOf<PowerThrottling>()))
            throttling = default;
        return new ProcessTuning(priority, memory, throttling.ControlMask, throttling.StateMask);
    }

    private static bool Write(SafeProcessHandle handle, ProcessTuning tuning, out string? problem)
    {
        problem = null;
        if (!SetPriorityClass(handle, tuning.Priority))
        {
            problem = LastError();
            return false;
        }
        // The other two are refinements some Windows versions don't have: the priority alone is worth keeping.
        if (tuning.MemoryPriority is { } memory && !SetProcessInformation(handle, ProcessMemoryPriority, ref memory, sizeof(uint)))
            Logger.Info("OptimizerSystem::Write", $"Memory priority not set: {LastError()}");
        var throttling = new PowerThrottling { Version = 1, ControlMask = tuning.ThrottleControl, StateMask = tuning.ThrottleState };
        if (!SetProcessInformation(handle, ProcessPowerThrottling, ref throttling, Marshal.SizeOf<PowerThrottling>()))
            Logger.Info("OptimizerSystem::Write", $"Power throttling not set: {LastError()}");
        return true;
    }

    /// <summary>A handle to that very process: a reused ID (another start time) isn't it.</summary>
    private static SafeProcessHandle? Open(ProcessEntry process, uint access, out string? problem)
    {
        problem = null;
        var handle = OpenProcess(access, false, process.Pid);
        if (handle.IsInvalid)
        {
            problem = LastError();
            handle.Dispose();
            return null;
        }
        // A process that ended can still be opened while anyone holds a handle to it.
        if (process.StartedAt is not { } expected || !GetProcessTimes(handle, out long started, out _, out _, out _)
            || Math.Abs((DateTime.FromFileTimeUtc(started) - expected).TotalSeconds) > 1
            || !GetExitCodeProcess(handle, out uint code) || code != StillActive)
        {
            problem = "it has already closed";
            handle.Dispose();
            return null;
        }
        return handle;
    }

    public void AskToClose(ProcessEntry process, bool hidden)
    {
        using (var alive = Open(process, QueryLimitedInformation, out _))
            if (alive is null)
                return;
        EnumWindows((window, _) =>
        {
            if (GetWindowThreadProcessId(window, out int pid) != 0 && pid == process.Pid && (hidden || IsWindowVisible(window)))
                PostMessage(window, WmClose, IntPtr.Zero, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
    }

    public bool End(ProcessEntry process, out string? problem)
    {
        using var handle = Open(process, Terminate | QueryLimitedInformation, out problem);
        if (handle is null)
            return false;
        if (TerminateProcess(handle, 0))
            return true;
        problem = LastError();
        return false;
    }

    // ---- Power -----------------------------------------------------------------------------------

    public bool OnBattery => GetSystemPowerStatus(out var status) && status.AcLine == 0;

    /// <summary>Windows' battery saver, null when it can't be asked.</summary>
    public static bool? BatterySaver => GetSystemPowerStatus(out var status) ? (status.SystemStatusFlag & 1) != 0 : null;

    public Guid? ActivePowerPlan()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out IntPtr pointer) != 0)
            return null;
        try { return Marshal.PtrToStructure<Guid>(pointer); }
        finally { LocalFree(pointer); }
    }

    public IReadOnlyList<PowerPlan> PowerPlans()
    {
        var plans = new List<PowerPlan>();
        for (uint i = 0; ; i++)
        {
            var id = Guid.Empty;
            int size = 16;
            if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, AccessScheme, i, ref id, ref size) != 0)
                return plans;
            // Every plan says what kind it is, which also recognises "Ultimate Performance" and the maker's own plans.
            var subgroup = NoSubgroup;
            var setting = PlanPersonality;
            uint kind = PowerReadACValueIndex(IntPtr.Zero, ref id, ref subgroup, ref setting, out uint value) == 0 ? value : 2;
            plans.Add(new PowerPlan(id, kind == 1, kind == 0));
        }
    }

    public bool SetPowerPlan(Guid plan) => PowerSetActiveScheme(IntPtr.Zero, ref plan) == 0;

    // Windows keeps one mode for the plug and one for the battery. Ours is always the plug's: asked for "the" mode, it would
    // tell the one in use, and what was changed on the plug could never be put back on battery.
    public Guid? PowerMode()
    {
        try
        {
            if (GetPluggedMode(out var plugged) == 0)
                return plugged;
        }
        catch (EntryPointNotFoundException) { }   // An older Windows, which only tells the one in use.
        try { return PowerGetActualOverlayScheme(out var mode) == 0 ? mode : null; }
        catch (EntryPointNotFoundException) { return null; }   // Before Windows 10 1709.
    }

    public bool SetPowerMode(Guid mode)
    {
        try
        {
            if (SetPluggedMode(ref mode) == 0 && OnBattery)
                return true;
        }
        catch (EntryPointNotFoundException) { }
        try { return PowerSetActiveOverlayScheme(mode) == 0; }
        catch (EntryPointNotFoundException) { return false; }
    }

    [DllImport("powrprof.dll", EntryPoint = "PowerGetUserConfiguredACPowerMode")] private static extern uint GetPluggedMode(out Guid mode);
    [DllImport("powrprof.dll", EntryPoint = "PowerSetUserConfiguredACPowerMode")] private static extern uint SetPluggedMode(ref Guid mode);

    // ---- The main screen -------------------------------------------------------------------------

    // DEVMODEW, 220 bytes: size at 68, bits per pixel at 168, width at 172, height at 176, rate at 184.
    private static byte[]? ReadMode(int index)
    {
        var mode = new byte[220];
        BitConverter.TryWriteBytes(mode.AsSpan(68), (ushort)mode.Length);
        return EnumDisplaySettings(null, index, mode) ? mode : null;
    }

    private static DisplayMode Describe(byte[] mode) => new(BitConverter.ToInt32(mode, 172), BitConverter.ToInt32(mode, 176), BitConverter.ToInt32(mode, 184));

    private static IEnumerable<byte[]> AllModes()
    {
        for (int i = 0; ReadMode(i) is { } mode; i++)
            if (BitConverter.ToInt32(mode, 168) == 32)
                yield return mode;
    }

    public DisplayMode? CurrentDisplayMode() => ReadMode(-1) is { } mode ? Describe(mode) : null;

    public IReadOnlyList<DisplayMode> DisplayModes() =>
        AllModes().Select(Describe).GroupBy(m => (m.Width, m.Height)).Select(g => g.MaxBy(m => m.Hz)!)
            .OrderByDescending(m => m.Width * m.Height).ToList();

    public bool SetDisplayMode(DisplayMode? mode)
    {
        const uint onlyForNow = 4;   // CDS_FULLSCREEN: nothing is saved
        if (mode is null)
            return ChangeDisplaySettings(null, null, IntPtr.Zero, 0, IntPtr.Zero) == 0;
        return AllModes().FirstOrDefault(m => Describe(m) == mode) is { } wanted
            && ChangeDisplaySettings(null, wanted, IntPtr.Zero, onlyForNow, IntPtr.Zero) == 0;
    }

    // ---- Graphics card per app -------------------------------------------------------------------

    public bool GpuPreferencesKeyExists
    {
        get
        {
            using var key = _user.OpenSubKey(GpuPreferencesKey);
            return key is not null;
        }
    }

    public string? ReadGpuPreference(string exe)
    {
        using var key = _user.OpenSubKey(GpuPreferencesKey);
        return key?.GetValue(exe) as string;
    }

    public bool WriteGpuPreference(string exe, string? value)
    {
        try
        {
            if (value is null)
            {
                using var key = _user.OpenSubKey(GpuPreferencesKey, writable: true);
                key?.DeleteValue(exe, throwOnMissingValue: false);
            }
            else
            {
                using var key = _user.CreateSubKey(GpuPreferencesKey);
                key.SetValue(exe, value, RegistryValueKind.String);
            }
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Logger.Warn("OptimizerSystem::GpuPreference", ex.Message);
            return false;
        }
    }

    public void RemoveEmptyGpuPreferencesKey()
    {
        using (var key = _user.OpenSubKey(GpuPreferencesKey))
            if (key is null || key.ValueCount > 0 || key.SubKeyCount > 0)
                return;
        try { _user.DeleteSubKey(GpuPreferencesKey, throwOnMissingSubKey: false); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException or InvalidOperationException)
        {
            Logger.Warn("OptimizerSystem::GpuPreference", ex.Message);
        }
    }

    // ---- Blox Code itself ------------------------------------------------------------------------

    /// <summary>
    /// Makes this process step back while a game runs: after Roblox for the processor, marked as
    /// background work (EcoQoS), and handing back the memory only its windows needed.
    /// </summary>
    public static void StepBack()
    {
        using var self = Process.GetCurrentProcess();
        if (Read(self.SafeHandle, out _) is not { } now)
            return;
        Write(self.SafeHandle, now with
        {
            Priority = ProcessTuning.BelowNormal,
            ThrottleControl = now.ThrottleControl | ProcessTuning.ExecutionSpeed,
            ThrottleState = now.ThrottleState | ProcessTuning.ExecutionSpeed,
        }, out _);
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        EmptyWorkingSet(self.SafeHandle);
    }

    /// <summary>
    /// A program started by one that runs below normal starts below normal too. A game link opened
    /// from a browser that was told to step back would so make Blox Code, and then Roblox, slow:
    /// before starting Roblox this process takes its normal place again. True if it had to.
    /// </summary>
    public static bool StandUp()
    {
        using var self = Process.GetCurrentProcess();
        if (GetPriorityClass(self.SafeHandle) is not (ProcessTuning.BelowNormal or ProcessTuning.Idle))
            return false;
        return SetPriorityClass(self.SafeHandle, ProcessTuning.Normal);
    }

    // ---- P/Invoke --------------------------------------------------------------------------------

    private static string LastError() => new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message;

    private const uint Terminate = 0x0001, SetInformation = 0x0200, QueryLimitedInformation = 0x1000;
    private const int ProcessMemoryPriority = 0, ProcessPowerThrottling = 4;
    private const uint WmClose = 0x0010, StillActive = 259;
    private const uint AccessScheme = 16;
    private static readonly Guid NoSubgroup = new("fea3413e-7e05-4911-9a71-700331f1c294");
    private static readonly Guid PlanPersonality = new("245d8541-3943-4422-b025-13a784f679b7");

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottling
    {
        public uint Version, ControlMask, StateMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte AcLine, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public uint BatteryLifeTime, BatteryFullLifeTime;
    }

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long creation, out long exit, out long kernel, out long user);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetPriorityClass(SafeProcessHandle process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetPriorityClass(SafeProcessHandle process, uint priorityClass);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessInformation(SafeProcessHandle process, int infoClass, out uint info, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessInformation(SafeProcessHandle process, int infoClass, ref PowerThrottling info, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(SafeProcessHandle process, int infoClass, ref uint info, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(SafeProcessHandle process, int infoClass, ref PowerThrottling info, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder path, ref int length);

    [DllImport("kernel32.dll", EntryPoint = "K32EmptyWorkingSet", SetLastError = true)]
    private static extern bool EmptyWorkingSet(SafeProcessHandle process);

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);

    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? device, int mode, [In, Out] byte[] settings);

    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettings(string? device, byte[]? mode, IntPtr window, uint flags, IntPtr parameter);

    // Behind the slider in Windows' power settings. Not in the documentation, so a refusal is simply accepted.
    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActualOverlayScheme(out Guid mode);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveOverlayScheme(Guid mode);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);

    [DllImport("powrprof.dll")]
    private static extern uint PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr subgroup, uint access, uint index, ref Guid buffer, ref int size);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid subgroup, ref Guid setting, out uint value);
}

/// <summary>Reads the real PC but refuses every change: a run in a throwaway folder must never tweak the computer it runs on.</summary>
public sealed class ReadOnlyOptimizerSystem(IOptimizerSystem real) : IOptimizerSystem
{
    private const string Refusal = "this is a sandboxed run";

    public IReadOnlyList<ProcessEntry> Processes(string name) => real.Processes(name);
    public string? PathOf(ProcessEntry process) => real.PathOf(process);
    public IReadOnlySet<int>? WindowOwners() => real.WindowOwners();
    public ProcessTuning? ReadTuning(ProcessEntry process, out string? problem) => real.ReadTuning(process, out problem);
    public bool WriteTuning(ProcessEntry process, ProcessTuning tuning, out string? problem) { problem = Refusal; return false; }
    public void AskToClose(ProcessEntry process, bool hidden) { }
    public bool End(ProcessEntry process, out string? problem) { problem = Refusal; return false; }
    public bool OnBattery => real.OnBattery;
    public Guid? ActivePowerPlan() => real.ActivePowerPlan();
    public IReadOnlyList<PowerPlan> PowerPlans() => real.PowerPlans();
    public bool SetPowerPlan(Guid plan) => false;
    public Guid? PowerMode() => real.PowerMode();
    public bool SetPowerMode(Guid mode) => false;
    public DisplayMode? CurrentDisplayMode() => real.CurrentDisplayMode();
    public IReadOnlyList<DisplayMode> DisplayModes() => real.DisplayModes();
    public bool SetDisplayMode(DisplayMode? mode) => false;
    public bool GpuPreferencesKeyExists => real.GpuPreferencesKeyExists;
    public string? ReadGpuPreference(string exe) => real.ReadGpuPreference(exe);
    public bool WriteGpuPreference(string exe, string? value) => false;
    public void RemoveEmptyGpuPreferencesKey() { }
}
