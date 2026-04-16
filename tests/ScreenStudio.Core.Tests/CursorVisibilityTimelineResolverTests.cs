using ScreenStudio.Core.Editing;
using ScreenStudio.Core.PostProcessing;

namespace ScreenStudio.Core.Tests;

public sealed class CursorVisibilityTimelineResolverTests
{
    [Fact]
    public void IsHidden_NoRanges_DefaultsToVisible()
    {
        var resolver = new CursorVisibilityTimelineResolver(new CursorVisibilityDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 10_000,
        });

        Assert.False(resolver.IsHidden(0));
        Assert.False(resolver.IsHidden(5_000));
    }

    [Fact]
    public void IsHidden_WithinRange_ReturnsTrue()
    {
        var resolver = new CursorVisibilityTimelineResolver(new CursorVisibilityDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 10_000,
            Ranges =
            [
                new CursorVisibilityRange
                {
                    EditedStartMs = 2_000,
                    EditedEndMs = 4_000,
                },
            ],
        });

        Assert.True(resolver.IsHidden(2_000));
        Assert.True(resolver.IsHidden(3_500));
    }

    [Fact]
    public void IsHidden_AfterRangeEnd_ReturnsFalse()
    {
        var resolver = new CursorVisibilityTimelineResolver(new CursorVisibilityDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 10_000,
            Ranges =
            [
                new CursorVisibilityRange
                {
                    EditedStartMs = 2_000,
                    EditedEndMs = 4_000,
                },
            ],
        });

        Assert.False(resolver.IsHidden(4_000));
        Assert.False(resolver.IsHidden(6_000));
    }

    [Fact]
    public void IsHidden_GapBetweenRanges_ReturnsFalse()
    {
        var resolver = new CursorVisibilityTimelineResolver(new CursorVisibilityDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 10_000,
            Ranges =
            [
                new CursorVisibilityRange
                {
                    EditedStartMs = 1_000,
                    EditedEndMs = 2_000,
                },
                new CursorVisibilityRange
                {
                    EditedStartMs = 4_000,
                    EditedEndMs = 5_000,
                },
            ],
        });

        Assert.True(resolver.IsHidden(1_500));
        Assert.False(resolver.IsHidden(3_000));
        Assert.True(resolver.IsHidden(4_500));
    }

    [Fact]
    public void IsHidden_DisabledRanges_AreIgnored()
    {
        var resolver = new CursorVisibilityTimelineResolver(new CursorVisibilityDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 10_000,
            Ranges =
            [
                new CursorVisibilityRange
                {
                    EditedStartMs = 1_000,
                    EditedEndMs = 3_000,
                    Enabled = false,
                },
                new CursorVisibilityRange
                {
                    EditedStartMs = 4_000,
                    EditedEndMs = 6_000,
                    Enabled = true,
                },
            ],
        });

        Assert.False(resolver.IsHidden(1_500));
        Assert.True(resolver.IsHidden(5_000));
    }

    [Fact]
    public void TryGetExitFadeProgress_AfterHiddenRange_ReturnsNormalizedProgress()
    {
        var resolver = new CursorVisibilityTimelineResolver(new CursorVisibilityDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 10_000,
            Ranges =
            [
                new CursorVisibilityRange
                {
                    EditedStartMs = 2_000,
                    EditedEndMs = 4_000,
                },
            ],
        });

        Assert.True(resolver.TryGetExitFadeProgress(4_060, 120, out float progress));
        Assert.InRange(progress, 0.49f, 0.51f);
    }

    [Fact]
    public void TryGetExitFadeProgress_InsideHiddenRange_ReturnsFalse()
    {
        var resolver = new CursorVisibilityTimelineResolver(new CursorVisibilityDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 10_000,
            Ranges =
            [
                new CursorVisibilityRange
                {
                    EditedStartMs = 2_000,
                    EditedEndMs = 4_000,
                },
            ],
        });

        Assert.False(resolver.TryGetExitFadeProgress(3_500, 120, out _));
    }

    [Fact]
    public void TryGetExitFadeProgress_AfterFadeWindow_ReturnsFalse()
    {
        var resolver = new CursorVisibilityTimelineResolver(new CursorVisibilityDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 10_000,
            Ranges =
            [
                new CursorVisibilityRange
                {
                    EditedStartMs = 2_000,
                    EditedEndMs = 4_000,
                },
            ],
        });

        Assert.False(resolver.TryGetExitFadeProgress(4_250, 120, out _));
    }
}
