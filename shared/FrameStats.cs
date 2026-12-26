namespace BloxCode.Core;

/// <summary>One FPS measurement, kept so the next one can be compared with it.</summary>
public sealed class FrameReading
{
    public DateTime At { get; set; }
    /// <summary>Frames per second over the whole measurement.</summary>
    public double Fps { get; set; }
    /// <summary>The same for its slowest hundredth: what a stutter feels like.</summary>
    public double LowFps { get; set; }
    /// <summary>The graphics preset in use, or "Custom".</summary>
    public string Setup { get; set; } = "";
}

/// <summary>From the moments the frames appeared to numbers people compare.</summary>
public static class FrameStats
{
    public const int Keep = 6;

    /// <param name="times">When each frame reached the screen, in 100 ns ticks, in order.</param>
    /// <returns>Null when there are too few frames to say anything (a minimized or frozen window).</returns>
    public static (double Fps, double LowFps)? From(IReadOnlyList<long> times)
    {
        // The same picture handed over twice has the same time: not a frame.
        var gaps = times.Zip(times.Skip(1), (a, b) => b - a).Where(gap => gap > 0).ToList();
        if (gaps.Count < 20)
            return null;
        double fps = TimeSpan.TicksPerSecond / gaps.Average();
        double low = TimeSpan.TicksPerSecond / gaps.OrderDescending().Take(Math.Max(1, gaps.Count / 100)).Average();
        return (fps, low);
    }
}
