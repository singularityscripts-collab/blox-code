namespace BloxCode.Core;

/// <summary>How the PC was doing at one moment of a game; null where it couldn't be read.</summary>
/// <param name="Gpu">0–1: how busy Roblox kept the graphics card.</param>
/// <param name="Cpu">0–1: the whole processor, everything running on it.</param>
/// <param name="PagesIn">Pages read back from the disk per second, 4 KB each.</param>
/// <param name="CpuLimit">0–1: the part of its speed Windows lets the processor use.</param>
/// <param name="Antivirus">Windows Defender's scanner, in processor cores.</param>
public sealed record SessionSample(double? Gpu, double? Cpu, long? FreeMemory, double? PagesIn, double? CpuLimit, double? Antivirus);

/// <summary>A whole game in a few numbers, kept in State.json until the next one.</summary>
public sealed class SessionReport
{
    public DateTime StartedAt { get; set; }
    public double Minutes { get; set; }
    public double? Gpu { get; set; }
    public double? Cpu { get; set; }
    public long? LeastFreeMemory { get; set; }
    // The part of the game (0–1) each of these went on for.
    public double ShortOfMemory { get; set; }
    public double SlowedDown { get; set; }
    public double Scanning { get; set; }

    /// <summary>What held the game back, going by the numbers alone. Never empty: "nothing here" is an answer too.</summary>
    public List<Finding> Judge()
    {
        var found = new List<Finding>();
        // A moment of it is normal while a game loads; a tenth of the whole game is felt.
        if (ShortOfMemory >= 0.1)
            found.Add(new("memory", FindingLevel.Important, L.T("The PC ran short of memory"), L.F($"For {ShortOfMemory * 100:0}% of the game there was almost none left, and Windows had to use the disk instead. That shows as freezes. Close the browser and other programs before playing.")));
        if (SlowedDown >= 0.1)
            found.Add(new("slowed", FindingLevel.Important, L.T("The processor was slowed down"), L.F($"For {SlowedDown * 100:0}% of the game Windows kept it below its full speed, usually because of heat or the power plan. Clear the vents and play with the charger in.")));
        if (Scanning >= 0.1)
            found.Add(new("scan", FindingLevel.Tip, L.T("Windows' antivirus was scanning"), L.F($"It was busy for {Scanning * 100:0}% of the game. It normally waits for the PC to be idle: leave the PC on for a while without playing and it finishes.")));

        if (Gpu >= 0.85)
            found.Add(new("gpu", FindingLevel.Tip, L.T("The graphics card was the limit"), L.T("It worked as hard as it could. A lighter graphics preset or a lower resolution while you play gives more FPS here.")));
        else if (Cpu >= 0.85)
            found.Add(new("cpu", FindingLevel.Tip, L.T("The processor was the limit"), L.T("The graphics card was waiting for it. Closing other programs helps more here than lighter graphics.")));
        else if (found.Count == 0 && Gpu is not null)
            found.Add(new("none", FindingLevel.Tip, L.T("The PC had room to spare"), L.T("Neither the processor nor the graphics card was at its limit. If it still felt slow, look at the FPS limit, the internet connection or the game itself.")));
        return found.OrderBy(f => f.Level).ToList();
    }
}

/// <summary>Adds the samples of one game up as they come, without keeping them.</summary>
public sealed class SessionTally(DateTime startedAt)
{
    /// <summary>Shorter than this says more about loading than about playing.</summary>
    public const int FewestSamples = 24;

    private int _count, _gpuCount, _cpuCount, _short, _slowed, _scanning;
    private double _gpu, _cpu;
    private long? _least;
    private DateTime _last;

    public void Add(SessionSample sample, DateTime now)
    {
        _count++;
        _last = now;
        if (sample.Gpu is { } gpu) { _gpu += gpu; _gpuCount++; }
        if (sample.Cpu is { } cpu) { _cpu += cpu; _cpuCount++; }
        if (sample.FreeMemory is { } free && (_least is null || free < _least))
            _least = free;
        // Reading from the disk alone is only a game loading; with little memory left it is Windows making room.
        if (sample.FreeMemory < 500L << 20 || sample.FreeMemory < 1200L << 20 && sample.PagesIn > 1000)
            _short++;
        if (sample.CpuLimit is > 0 and < 0.8)
            _slowed++;
        if (sample.Antivirus > 0.4)
            _scanning++;
    }

    public SessionReport? Report() => _count < FewestSamples ? null : new SessionReport
    {
        StartedAt = startedAt,
        Minutes = (_last - startedAt).TotalMinutes,
        Gpu = _gpuCount == 0 ? null : _gpu / _gpuCount,
        Cpu = _cpuCount == 0 ? null : _cpu / _cpuCount,
        LeastFreeMemory = _least,
        ShortOfMemory = (double)_short / _count,
        SlowedDown = (double)_slowed / _count,
        Scanning = (double)_scanning / _count,
    };
}
