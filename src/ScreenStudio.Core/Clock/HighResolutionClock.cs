namespace ScreenStudio.Core.Clock;

/// <summary>
/// Shared high-resolution timestamp source for all recording streams.
/// Uses Stopwatch internally (QPC-based, ~100ns resolution on Windows).
/// Thread-safe: all reads are lockless.
/// </summary>
public sealed class HighResolutionClock
{
    private readonly System.Diagnostics.Stopwatch _stopwatch = new();

    public void Start() => _stopwatch.Start();
    public void Stop()  => _stopwatch.Stop();

    /// <summary>Current elapsed ticks (Stopwatch.Frequency units)</summary>
    public long ElapsedTicks => _stopwatch.ElapsedTicks;

    /// <summary>Current elapsed time as TimeSpan</summary>
    public TimeSpan Elapsed => _stopwatch.Elapsed;

    /// <summary>Convert Stopwatch ticks to 100-nanosecond units (MF/ffmpeg PTS convention)</summary>
    public long ToMFTimestamp(long ticks)
        => (long)(ticks * 10_000_000.0 / System.Diagnostics.Stopwatch.Frequency);

    /// <summary>Ticks per second (for calculating intervals)</summary>
    public static long Frequency => System.Diagnostics.Stopwatch.Frequency;
}
