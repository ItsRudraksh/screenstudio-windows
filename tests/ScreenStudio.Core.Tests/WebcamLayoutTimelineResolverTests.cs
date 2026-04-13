using ScreenStudio.Core.Editing;
using ScreenStudio.Core.PostProcessing;

namespace ScreenStudio.Core.Tests;

public sealed class WebcamLayoutTimelineResolverTests
{
    [Fact]
    public void Resolve_NoEvents_DefaultsToPictureInPicture()
    {
        var resolver = new WebcamLayoutTimelineResolver(new WebcamLayoutDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 10_000,
        });

        Assert.Equal(WebcamLayoutMode.PictureInPicture, resolver.Resolve(0));
        Assert.Equal(WebcamLayoutMode.PictureInPicture, resolver.Resolve(5_000));
    }

    [Fact]
    public void Resolve_WithinRange_SelectsRangeMode()
    {
        var resolver = new WebcamLayoutTimelineResolver(new WebcamLayoutDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 10_000,
            Events =
            [
                new WebcamLayoutEvent
                {
                    EditedStartMs = 2_000,
                    EditedEndMs = 4_000,
                    Mode = WebcamLayoutMode.Hidden,
                },
            ],
        });

        Assert.Equal(WebcamLayoutMode.Hidden, resolver.Resolve(2_000));
        Assert.Equal(WebcamLayoutMode.Hidden, resolver.Resolve(3_500));
    }

    [Fact]
    public void Resolve_AfterRangeEnd_ReturnsToPictureInPicture()
    {
        var resolver = new WebcamLayoutTimelineResolver(new WebcamLayoutDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 10_000,
            Events =
            [
                new WebcamLayoutEvent
                {
                    EditedStartMs = 2_000,
                    EditedEndMs = 4_000,
                    Mode = WebcamLayoutMode.FullScreen,
                },
            ],
        });

        Assert.Equal(WebcamLayoutMode.PictureInPicture, resolver.Resolve(4_000));
        Assert.Equal(WebcamLayoutMode.PictureInPicture, resolver.Resolve(6_000));
    }

    [Fact]
    public void Resolve_GapBetweenRanges_ReturnsToPictureInPicture()
    {
        var resolver = new WebcamLayoutTimelineResolver(new WebcamLayoutDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 10_000,
            Events =
            [
                new WebcamLayoutEvent
                {
                    EditedStartMs = 1_000,
                    EditedEndMs = 2_000,
                    Mode = WebcamLayoutMode.Hidden,
                },
                new WebcamLayoutEvent
                {
                    EditedStartMs = 4_000,
                    EditedEndMs = 5_000,
                    Mode = WebcamLayoutMode.FullScreen,
                },
            ],
        });

        Assert.Equal(WebcamLayoutMode.Hidden, resolver.Resolve(1_500));
        Assert.Equal(WebcamLayoutMode.PictureInPicture, resolver.Resolve(3_000));
        Assert.Equal(WebcamLayoutMode.FullScreen, resolver.Resolve(4_500));
    }

    [Fact]
    public void Resolve_DisabledRanges_AreIgnored()
    {
        var resolver = new WebcamLayoutTimelineResolver(new WebcamLayoutDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 10_000,
            Events =
            [
                new WebcamLayoutEvent
                {
                    EditedStartMs = 1_000,
                    EditedEndMs = 3_000,
                    Mode = WebcamLayoutMode.Hidden,
                    Enabled = false,
                },
                new WebcamLayoutEvent
                {
                    EditedStartMs = 4_000,
                    EditedEndMs = 6_000,
                    Mode = WebcamLayoutMode.FullScreen,
                    Enabled = true,
                },
            ],
        });

        Assert.Equal(WebcamLayoutMode.PictureInPicture, resolver.Resolve(1_500));
        Assert.Equal(WebcamLayoutMode.FullScreen, resolver.Resolve(5_000));
    }
}
