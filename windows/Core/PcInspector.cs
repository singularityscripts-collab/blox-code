using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace BloxCode.Core;

/// <summary>
/// Measures what the Optimize page reports on (see PcCheck for the verdicts). Reads only, needs no
/// administrator rights, and whatever can't be read is left out rather than guessed.
/// </summary>
public static class PcInspector
{
    /// <summary>"Intel(R) Core(TM) i5-5200U CPU @ 2.20GHz" as people write it: "Intel Core i5-5200U".</summary>
    public static string ProcessorName
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            string name = key?.GetValue("ProcessorNameString") as string ?? "";
            name = System.Text.RegularExpressions.Regex.Replace(name, @"\((R|TM)\)|\s+CPU\b.*|\s+@.*|\s+\d+-Core Processor.*|\s+with .*", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return System.Text.RegularExpressions.Regex.Replace(name, @"\s+", " ").Trim();
        }
    }

    /// <summary>Takes about a second: how busy the processor is has to be watched for a moment.</summary>
    public static async Task<PcFacts> InspectAsync()
    {
        var players = Optimizer.Pc.Processes(Optimizer.PlayerProcess);
        var owners = Optimizer.Pc.WindowOwners();
        var open = players.Where(p => owners?.Contains(p.Pid) == true).ToList();
        // One that is still starting isn't "hidden" yet, and without an answer from Windows none is.
        var hidden = owners is null ? new() : players.Where(p => !owners.Contains(p.Pid) && DateTime.UtcNow - p.StartedAt > PlaySession.Starting).ToList();

        double? busy = open.Count == 0 ? await CpuBusyAsync() : null;
        return await Task.Run(() =>
        {
            var plans = Optimizer.Pc.PowerPlans();
            var active = Optimizer.Pc.ActivePowerPlan();
            var (total, available) = Memory();
            string drive = Path.GetPathRoot(Path.GetFullPath(Paths.Base)) ?? "C:\\";
            var (hz, maxHz) = RefreshRates();
            return new PcFacts
            {
                RamTotal = total,
                RamAvailable = available,
                OnBattery = Optimizer.Pc.OnBattery,
                BatterySaver = WindowsOptimizerSystem.BatterySaver,
                PowerSaverPlan = plans.FirstOrDefault(p => p.Id == active)?.IsPowerSaver,
                Memory = MemorySticksFromFirmware(),
                Gpu = PcProfile.Current.Gpu,
                GpuDriverDate = GpuDriverDate(PcProfile.Current.Gpu?.Name),
                DiskFree = Try(() => (long?)new DriveInfo(drive).AvailableFreeSpace),
                HardDisk = IsHardDisk(drive),
                RobloxWindows = open.Count,
                HiddenRoblox = hidden.Count,
                HiddenRobloxBytes = hidden.Sum(p => WorkingSet(p.Pid)),
                BackgroundRecording = BackgroundRecording(),
                GameModeOff = UserDword(@"Software\Microsoft\GameBar", "AutoGameModeEnabled") == 0,
                RobloxStartsWithWindows = StartsWithWindows("RobloxPlayer"),
                RefreshHz = hz,
                MaxRefreshHz = maxHz,
                CpuBusy = busy,
                CpuLimit = CpuLimit(),
                HeavyPrograms = HeavyPrograms(),
            };
        });
    }

    /// <summary>Open programs with a window that may be added to the background list, the biggest first.</summary>
    public static List<(string Name, string Path, long Bytes)> CandidatesForBackground()
    {
        var owners = Optimizer.Pc.WindowOwners() ?? new HashSet<int>();
        var found = new Dictionary<string, (string Name, string Path, long Bytes)>(StringComparer.OrdinalIgnoreCase);
        var sizes = MemoryByName();
        foreach (var process in Process.GetProcesses())
            using (process)
            {
                if (!owners.Contains(process.Id) || found.ContainsKey(process.ProcessName))
                    continue;
                if (Optimizer.Pc.Processes(process.ProcessName).FirstOrDefault(p => p.Pid == process.Id) is not { } entry
                    || Optimizer.Pc.PathOf(entry) is not { } path || !BackgroundPrograms.IsAllowed(path))
                    continue;
                found[process.ProcessName] = (FriendlyName(path), path, sizes.GetValueOrDefault(process.ProcessName));
            }
        return found.Values.OrderByDescending(p => p.Bytes).ToList();
    }

    public static string FriendlyName(string path) =>
        Try(() => FileVersionInfo.GetVersionInfo(path).FileDescription) is { Length: > 0 } description ? description.Trim() : Path.GetFileNameWithoutExtension(path);

    // ---- The measurements ------------------------------------------------------------------------

    private static List<(string Name, long Bytes)> HeavyPrograms() =>
        MemoryByName().Where(p => p.Value >= 300L << 20 && !p.Key.StartsWith("Roblox", StringComparison.OrdinalIgnoreCase)
                                  && p.Key is not ("svchost" or "Memory Compression" or "dwm" or "explorer" or "BloxCode"))
            .OrderByDescending(p => p.Value).Take(5).Select(p => (p.Key, p.Value)).ToList();

    /// <summary>Memory in use per program, all its processes together, not counting what they share twice.</summary>
    private static Dictionary<string, long> MemoryByName()
    {
        var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
            using (process)
            {
                try { sizes[process.ProcessName] = sizes.GetValueOrDefault(process.ProcessName) + Math.Min(process.WorkingSet64, process.PrivateMemorySize64); }
                catch (InvalidOperationException) { }   // Ended meanwhile.
            }
        return sizes;
    }

    private static long WorkingSet(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.WorkingSet64;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return 0; }
    }

    private static (long? Total, long? Available) Memory()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? ((long)status.TotalPhys, (long)status.AvailPhys) : (null, null);
    }

    private static MemorySticks? MemorySticksFromFirmware()
    {
        const uint rsmb = 0x52534D42;   // 'RSMB'
        uint size = GetSystemFirmwareTable(rsmb, 0, null, 0);
        if (size == 0)
            return null;
        var raw = new byte[size];
        return GetSystemFirmwareTable(rsmb, 0, raw, size) == size ? MemorySticks.Parse(raw) : null;
    }

    private static DateTime? GpuDriverDate(string? gpu) => gpu is null ? null : Try(() =>
    {
        using var display = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        foreach (string sub in display?.GetSubKeyNames().Where(n => n.All(char.IsDigit)) ?? Enumerable.Empty<string>())
        {
            using var key = display!.OpenSubKey(sub);
            if ((key?.GetValue("DriverDesc") as string)?.Trim() == gpu
                && DateTime.TryParseExact(key?.GetValue("DriverDate") as string, "M-d-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return (DateTime?)date;
        }
        return null;
    });

    /// <summary>Xbox Game Bar's "Record in the background while I'm playing a game". Off unless the user turned it on.</summary>
    private static bool BackgroundRecording() =>
        UserDword(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled") == 1
        && UserDword(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled") != 0;

    /// <summary>An entry in this user's startup list that hasn't been switched off in Task Manager or Settings.</summary>
    private static bool? StartsWithWindows(string name) => Try(() =>
    {
        using var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        using var approved = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
        // The first byte says whether it is on: even = on, odd = switched off by the user.
        return (bool?)(run?.GetValueNames().Any(n => n.StartsWith(name, StringComparison.OrdinalIgnoreCase)
            && !(approved?.GetValue(n) is byte[] { Length: > 0 } state && (state[0] & 1) == 1)) == true);
    });

    public static int? RefreshHz => RefreshRates().Current;

    private static int? UserDword(string path, string name) => Try(() =>
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(name) as int?;
    });

    private static async Task<double?> CpuBusyAsync()
    {
        if (!GetSystemTimes(out long idle1, out long kernel1, out long user1))
            return null;
        await Task.Delay(1000);
        if (!GetSystemTimes(out long idle2, out long kernel2, out long user2))
            return null;
        // Kernel time includes the idle time.
        double all = kernel2 - kernel1 + (user2 - user1);
        return all <= 0 ? null : Math.Clamp(1 - (idle2 - idle1) / all, 0, 1);
    }

    private static double? CpuLimit()
    {
        const int processorInformation = 11;
        int cpus = Environment.ProcessorCount, size = Marshal.SizeOf<ProcessorPower>();
        var info = new ProcessorPower[cpus];
        if (CallNtPowerInformation(processorInformation, IntPtr.Zero, 0, info, size * cpus) != 0 || info.Any(i => i.MaxMhz == 0))
            return null;
        return info.Min(i => i.MhzLimit / (double)i.MaxMhz);
    }

    /// <summary>The disk says whether reading somewhere else costs it time: only one with moving parts does.</summary>
    private static bool? IsHardDisk(string drive)
    {
        // No access rights are asked for: enough to ask the question, and allowed without an administrator.
        using var volume = CreateFile(@"\\.\" + drive.TrimEnd('\\'), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (volume.IsInvalid)
            return null;
        const uint queryProperty = 0x2D1400;
        var query = new byte[12];
        query[0] = 7;   // StorageDeviceSeekPenaltyProperty
        var answer = new byte[12];   // Version, Size, IncursSeekPenalty
        return DeviceIoControl(volume, queryProperty, query, query.Length, answer, answer.Length, out int read, IntPtr.Zero) && read >= 9 ? answer[8] != 0 : null;
    }

    /// <summary>The main screen's refresh rate and the highest it offers at the same size.</summary>
    private static (int? Current, int? Max) RefreshRates()
    {
        // DEVMODEW: 220 bytes; dmSize at 68, width at 172, height at 176, frequency at 184.
        static bool Mode(int index, byte[] mode)
        {
            Array.Clear(mode);
            BitConverter.TryWriteBytes(mode.AsSpan(68), (ushort)mode.Length);
            return EnumDisplaySettings(null, index, mode);
        }
        var current = new byte[220];
        if (!Mode(-1, current) || BitConverter.ToInt32(current, 184) is var hz && hz <= 1)
            return (null, null);
        int max = hz;
        var other = new byte[220];
        for (int i = 0; Mode(i, other); i++)
            if (other.AsSpan(172, 8).SequenceEqual(current.AsSpan(172, 8)))
                max = Math.Max(max, BitConverter.ToInt32(other, 184));
        return (hz, max);
    }

    private static T? Try<T>(Func<T?> read)
    {
        try { return read(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            Logger.Info("PcInspector", ex.Message);
            return default;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessorPower
    {
        public uint Number, MaxMhz, CurrentMhz, MhzLimit, MaxIdleState, CurrentIdleState;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DllImport("kernel32.dll")]
    private static extern uint GetSystemFirmwareTable(uint provider, uint table, byte[]? buffer, uint size);

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("powrprof.dll")]
    private static extern uint CallNtPowerInformation(int level, IntPtr input, int inputSize, [Out] ProcessorPower[] output, int outputSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll")]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);

    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? device, int mode, [In, Out] byte[] settings);
}
