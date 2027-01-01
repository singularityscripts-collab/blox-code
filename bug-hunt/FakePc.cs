using System.IO;
using System.Runtime.InteropServices;
using BloxCode.Core;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace BugHunt;

/// <summary>A pretend PC for the optimizer's checks: nothing here reaches the real power plan, registry or programs.</summary>
public sealed class FakePc : IOptimizerSystem
{
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e"), Fast = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"), Saver = new("a1841308-3541-4fab-bc81-f71556f20b4a");

    public sealed class Proc
    {
        public required ProcessEntry Entry;
        public ProcessTuning Tuning = new(ProcessTuning.Normal, 5, 0, 0);
        public string? Path;
        public bool Window, Refuses, IgnoresClose;
        public int Attempts, AskedToClose, Ended;
    }

    private int _nextPid = 900_000;
    public readonly List<Proc> Running = new();
    public Guid Active = Balanced;
    public List<PowerPlan> Plans = new() { new(Balanced, false, false), new(Fast, true, false), new(Saver, false, true) };
    public readonly List<Guid> PlanChanges = new();
    public bool WindowsUnknown;
    /// <summary>Runs just before each change, to look at what is on disk at that moment.</summary>
    public Action? BeforeChange;

    public Proc Start(string name, DateTime startedAt, bool window = false, string? path = null)
    {
        int pid = _nextPid += 4;
        var proc = new Proc { Entry = new ProcessEntry(pid, name, startedAt), Window = window, Path = path ?? $@"C:\Apps\{name}\{name}.exe" };
        Running.Add(proc);
        return proc;
    }

    private Proc? Find(ProcessEntry process) => Running.FirstOrDefault(p => p.Entry == process);

    public IReadOnlyList<ProcessEntry> Processes(string name) =>
        Running.Where(p => p.Entry.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Entry).ToList();
    public string? PathOf(ProcessEntry process) => Find(process)?.Path;
    public IReadOnlySet<int>? WindowOwners() => WindowsUnknown ? null : Running.Where(p => p.Window).Select(p => p.Entry.Pid).ToHashSet();

    public ProcessTuning? ReadTuning(ProcessEntry process, out string? problem)
    {
        var p = Find(process)!;
        p.Attempts++;
        problem = p.Refuses ? "Access is denied" : null;
        return p.Refuses ? null : p.Tuning;
    }

    public bool WriteTuning(ProcessEntry process, ProcessTuning tuning, out string? problem)
    {
        var p = Find(process)!;
        problem = p.Refuses ? "Access is denied" : null;
        if (p.Refuses)
            return false;
        BeforeChange?.Invoke();
        p.Tuning = tuning;
        return true;
    }

    public void AskToClose(ProcessEntry process, bool hidden)
    {
        var p = Find(process)!;
        p.AskedToClose++;
        if (!p.IgnoresClose)
            Running.Remove(p);
    }

    public bool End(ProcessEntry process, out string? problem)
    {
        var p = Find(process)!;
        p.Ended++;
        problem = p.Refuses ? "Access is denied" : null;
        if (!p.Refuses)
            Running.Remove(p);
        return !p.Refuses;
    }

    public bool OnBattery { get; set; }
    public Guid? ActivePowerPlan() => Active;
    public IReadOnlyList<PowerPlan> PowerPlans() => Plans;
    public bool SetPowerPlan(Guid plan)
    {
        if (Plans.All(p => p.Id != plan))
            return false;
        BeforeChange?.Invoke();
        Active = plan;
        PlanChanges.Add(plan);
        return true;
    }

    /// <summary>Null: a Windows without power modes.</summary>
    public Guid? Mode;
    public Guid? PowerMode() => Mode;
    public bool ModeRefuses;
    public bool SetPowerMode(Guid mode)
    {
        if (ModeRefuses)
            return false;
        BeforeChange?.Invoke();
        Mode = mode;
        return true;
    }

    public static readonly DisplayMode Normal = new(1920, 1080, 144);
    public DisplayMode Screen = Normal;
    public bool ScreenRefuses;
    public DisplayMode? CurrentDisplayMode() => Screen;
    public IReadOnlyList<DisplayMode> DisplayModes() => new DisplayMode[] { Normal, new(1600, 900, 144), new(1280, 1024, 75), new(1280, 720, 60), new(800, 450, 60) };
    public bool SetDisplayMode(DisplayMode? mode)
    {
        if (ScreenRefuses)
            return false;
        BeforeChange?.Invoke();
        Screen = mode ?? Normal;
        return true;
    }

    public bool GpuPreferencesKeyExists => throw new NotSupportedException();
    public string? ReadGpuPreference(string exe) => throw new NotSupportedException();
    public bool WriteGpuPreference(string exe, string? value) => throw new NotSupportedException();
    public void RemoveEmptyGpuPreferencesKey() => throw new NotSupportedException();
}

/// <summary>A registry kept in a file of its own (RegLoadAppKey): real registry behaviour, never the user's registry.</summary>
public static class PrivateRegistry
{
    public static RegistryKey Open(string file)
    {
        int error = RegLoadAppKey(file, out var handle, 0xF003F, 0, 0);   // KEY_ALL_ACCESS
        return error == 0 ? RegistryKey.FromHandle(handle) : throw new IOException($"RegLoadAppKey failed: {error}");
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegLoadAppKey(string file, out SafeRegistryHandle key, uint access, uint options, uint reserved);
}
