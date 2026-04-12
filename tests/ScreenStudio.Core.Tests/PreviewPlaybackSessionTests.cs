using ScreenStudio.Core.Export;

namespace ScreenStudio.Core.Tests;

public sealed class PreviewPlaybackSessionTests
{
    [Fact]
    public void ClampEditedMs_ClampsToTimelineBounds()
    {
        Assert.Equal(0, PreviewPlaybackSession.ClampEditedMs(-25, 10_000), 3);
        Assert.Equal(5_000, PreviewPlaybackSession.ClampEditedMs(5_000, 10_000), 3);
        Assert.Equal(10_000, PreviewPlaybackSession.ClampEditedMs(15_000, 10_000), 3);
    }

    [Fact]
    public void RequiresResetForEditedTime_ReturnsFalse_WhenNoFrameHasRendered()
    {
        Assert.False(PreviewPlaybackSession.RequiresResetForEditedTime(null, 250));
    }

    [Fact]
    public void RequiresResetForEditedTime_ReturnsFalse_ForSameOrLaterPlayhead()
    {
        Assert.False(PreviewPlaybackSession.RequiresResetForEditedTime(1_000, 1_000));
        Assert.False(PreviewPlaybackSession.RequiresResetForEditedTime(1_000, 1_250));
    }

    [Fact]
    public void RequiresResetForEditedTime_AllowsTinyFloatingPointJitter()
    {
        Assert.False(PreviewPlaybackSession.RequiresResetForEditedTime(1_000, 999.995));
    }

    [Fact]
    public void RequiresResetForEditedTime_ReturnsTrue_ForMeaningfulBackwardSeek()
    {
        Assert.True(PreviewPlaybackSession.RequiresResetForEditedTime(1_000, 900));
    }
}
