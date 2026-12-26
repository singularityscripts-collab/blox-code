namespace BloxCode.Core;

/// <summary>
/// How fast a download is going, from what arrived in the last few seconds. Only bytes that came
/// over the network count: packages found in the cache would make the speed and the time left lie.
/// </summary>
public sealed class DownloadRate
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(5), Warmup = TimeSpan.FromSeconds(1.5);
    private readonly Queue<(TimeSpan At, long Bytes)> _samples = new();
    private readonly object _lock = new();
    private long _received;

    /// <summary>Notes bytes that just arrived; <paramref name="at"/> is the time since the download began.</summary>
    public void Add(long bytes, TimeSpan at)
    {
        lock (_lock)
        {
            _received += Math.Max(0, bytes);
            _samples.Enqueue((at, _received));
            while (_samples.Count > 2 && at - _samples.Peek().At > Window)
                _samples.Dequeue();
        }
    }

    /// <summary>Bytes a second lately; null until there is enough to tell.</summary>
    public double? PerSecond
    {
        get
        {
            lock (_lock)
            {
                if (_samples.Count < 2)
                    return null;
                var (from, start) = _samples.Peek();
                var (to, end) = _samples.Last();
                return to - from < Warmup || end <= start ? null : (end - start) / (to - from).TotalSeconds;
            }
        }
    }

    /// <summary>"8.2 MB/s · about 15 s left"; empty until it can be told.</summary>
    public string Describe(long remaining)
    {
        if (PerSecond is not { } speed)
            return "";
        string rate = speed >= 1 << 20 ? $"{speed / (1 << 20):0.0} MB/s" : $"{speed / 1024:0} KB/s";
        return remaining <= 0 ? rate : $"{rate} · {TimeLeft(TimeSpan.FromSeconds(remaining / speed))}";
    }

    private static string TimeLeft(TimeSpan time) =>
        time.TotalSeconds < 5 ? L.T("almost there")
        : time.TotalSeconds < 60 ? L.F($"about {Math.Ceiling(time.TotalSeconds / 5) * 5:0} s left")
        : time.TotalMinutes < 90 ? L.F($"about {Math.Ceiling(time.TotalMinutes):0} min left")
        : L.F($"about {time.TotalHours:0} h left");
}
