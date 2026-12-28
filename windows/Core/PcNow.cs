using System.Runtime.InteropServices;

namespace BloxCode.Core;

/// <summary>How the PC is right now, for the bar over the game: cheap enough to ask every second.</summary>
public sealed class PcNow
{
    private long _idle, _total;

    public PcNow() => Cpu();

    /// <summary>How busy the processor was since the last call, 0–100.</summary>
    public int Cpu()
    {
        if (!GetSystemTimes(out long idle, out long kernel, out long user))
            return 0;
        long total = kernel + user, spent = total - _total, resting = idle - _idle;   // Kernel time includes the idle one.
        (_idle, _total) = (idle, total);
        return spent <= 0 ? 0 : (int)Math.Clamp(Math.Round(100.0 * (spent - resting) / spent), 0, 100);
    }

    /// <summary>The part of the memory in use, 0–100.</summary>
    public static int Memory()
    {
        var status = new MemoryStatus { Length = Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? status.Load : 0;
    }

    /// <summary>The battery's charge and whether it is plugged in; null on a PC without one.</summary>
    public static (int Percent, bool Charging)? Battery() =>
        GetSystemPowerStatus(out var status) && (status.Flags & 128) == 0 && status.Percent <= 100 ? (status.Percent, status.Plugged == 1) : null;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus { public int Length, Load; public long Total, Free, TotalPage, FreePage, TotalVirtual, FreeVirtual, Extended; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus { public byte Plugged, Flags, Percent, Saver; public int Left, Full; }

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);
}
