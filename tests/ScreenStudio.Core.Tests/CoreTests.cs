using ScreenStudio.Core.Clock;
using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public class HighResolutionClockTests
{
    [Fact]
    public void Clock_StartsAtZero_ThenAdvances()
    {
        var clock = new HighResolutionClock();
        clock.Start();
        long t0 = clock.ElapsedTicks;
        Thread.Sleep(10);
        long t1 = clock.ElapsedTicks;
        Assert.True(t1 > t0, "Clock should advance after sleep");
    }

    [Fact]
    public void Clock_ToMFTimestamp_ReturnsPositiveValue()
    {
        var clock = new HighResolutionClock();
        clock.Start();
        Thread.Sleep(5);
        long mf = clock.ToMFTimestamp(clock.ElapsedTicks);
        Assert.True(mf > 0, "MF timestamp should be positive");
    }

    [Fact]
    public void Clock_Frequency_IsPositive()
    {
        Assert.True(HighResolutionClock.Frequency > 0);
    }
}

public class SessionMetadataTests
{
    [Fact]
    public void SessionMetadata_Defaults_AreZeroOrNull()
    {
        var meta = new SessionMetadata();
        Assert.Equal(0, meta.Width);
        Assert.Equal(0, meta.Height);
        Assert.Equal(0, meta.TotalFrames);
        Assert.False(meta.SystemAudioCaptured);
        Assert.False(meta.MicAudioCaptured);
    }

    [Fact]
    public void SessionMetadata_InitWith_StoresProperties()
    {
        var meta = new SessionMetadata
        {
            Width      = 1920,
            Height     = 1080,
            TargetFps  = 60,
            DurationMs = 5000.0,
        };
        Assert.Equal(1920, meta.Width);
        Assert.Equal(1080, meta.Height);
        Assert.Equal(60,   meta.TargetFps);
        Assert.Equal(5000.0, meta.DurationMs);
    }
}
