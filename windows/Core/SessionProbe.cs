using System.Runtime.InteropServices;

namespace BloxCode.Core;

/// <summary>
/// Reads Windows' own performance counters, the ones behind Task Manager, while a game runs. By
/// their English names, so it works in any language, and without administrator rights. A counter this
/// PC doesn't have is left out.
/// </summary>
public sealed class SessionProbe : IDisposable
{
    private readonly IntPtr _query;
    private readonly IntPtr _gpu, _cpu, _pages, _limit, _antivirus, _memory;

    public SessionProbe()
    {
        if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0)
            return;
        IntPtr Add(string path) => PdhAddEnglishCounter(_query, path, IntPtr.Zero, out IntPtr counter) == 0 ? counter : IntPtr.Zero;
        _gpu = Add(@"\GPU Engine(*engtype_3D)\Utilization Percentage");
        _cpu = Add(@"\Processor Information(_Total)\% Processor Time");
        _pages = Add(@"\Memory\Pages Input/sec");
        _memory = Add(@"\Memory\Available Bytes");
        _limit = Add(@"\Processor Information(_Total)\% Performance Limit");
        _antivirus = Add(@"\Process(MsMpEng)\% Processor Time");
        PdhCollectQueryData(_query);   // Rates are between two readings: this is the first.
    }

    /// <summary>What happened since the last call.</summary>
    public SessionSample? Sample(IEnumerable<int> players)
    {
        if (_query == IntPtr.Zero || PdhCollectQueryData(_query) != 0)
            return null;
        static double? Part(double? percent) => percent is { } p ? Math.Clamp(p / 100, 0, 1) : null;
        return new SessionSample(Part(Gpu(players.Select(pid => $"pid_{pid}_").ToList())), Part(Value(_cpu)), (long?)Value(_memory), Value(_pages), Part(Value(_limit)), Value(_antivirus) / 100);
    }

    /// <summary>All of Roblox's 3D work; each instance is named after its process: "pid_1234_luid_…".</summary>
    private double? Gpu(List<string> players)
    {
        if (_gpu == IntPtr.Zero)
            return null;
        uint size = 0;
        if (PdhGetFormattedCounterArray(_gpu, FormatDouble, ref size, out _, IntPtr.Zero) != MoreData || size == 0)
            return null;
        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(_gpu, FormatDouble, ref size, out uint count, buffer) != 0)
                return null;
            double? sum = null;
            int step = Marshal.SizeOf<Item>();
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<Item>(buffer + i * step);
                if (item.Value.Status <= 1 && Marshal.PtrToStringUni(item.Name) is { } name && players.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                    sum = (sum ?? 0) + item.Value.Double;
            }
            return sum;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static double? Value(IntPtr counter) =>
        counter != IntPtr.Zero && PdhGetFormattedCounterValue(counter, FormatDouble, IntPtr.Zero, out var value) == 0 && value.Status <= 1 ? value.Double : null;

    public void Dispose()
    {
        if (_query != IntPtr.Zero)
            PdhCloseQuery(_query);
    }

    private const uint FormatDouble = 0x200, MoreData = 0x800007D2;

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct CounterValue
    {
        [FieldOffset(0)] public uint Status;   // 0 and 1 are valid data
        [FieldOffset(8)] public double Double;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Item
    {
        public IntPtr Name;
        public CounterValue Value;
    }

    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? source, IntPtr user, out IntPtr query);

    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out CounterValue value);

    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr items);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);
}
