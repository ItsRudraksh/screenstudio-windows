using SkiaSharp;
using ScreenStudio.Core.Compositing;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Tests;

public class ReactiveWebcamLayoutTests
{
    private static ExportSettings MakeSettings() => new()
    {
        WebcamReactivePipEnabled = true,
        WebcamReactiveInfluenceMarginPx = 48,
        WebcamReactiveMaxOffsetPx = 72,
        WebcamReactiveMinScale = 0.92f,
        WebcamPosition = WebcamPosition.BottomLeft,
    };

    [Fact]
    public void Resolve_FarCursor_KeepsBaseRect()
    {
        var resolver = new WebcamReactiveLayoutResolver(MakeSettings());
        var baseRect = new SKRect(96, 252, 288, 444);

        var layout = resolver.Resolve(baseRect, new SKPoint(700, 40), 1f);

        Assert.Equal(baseRect, layout.DestinationRect);
        Assert.Equal(1f, layout.Scale);
        Assert.Equal(0f, layout.RetreatFactor);
    }

    [Fact]
    public void Resolve_CursorInsideInfluenceZone_RetreatsInward()
    {
        var resolver = new WebcamReactiveLayoutResolver(MakeSettings());
        var baseRect = new SKRect(96, 252, 288, 444);

        var layout = resolver.Resolve(baseRect, new SKPoint(150, 320), 1f);

        Assert.True(layout.RetreatFactor > 0f);
        Assert.True(layout.DestinationRect.Left > baseRect.Left);
        Assert.True(layout.DestinationRect.Top < baseRect.Top);
        Assert.InRange(layout.Scale, 0.92f, 0.999f);
    }

    [Fact]
    public void Resolve_HiddenCursor_DoesNotRetreat()
    {
        var resolver = new WebcamReactiveLayoutResolver(MakeSettings());
        var baseRect = new SKRect(96, 252, 288, 444);

        var layout = resolver.Resolve(baseRect, new SKPoint(150, 320), 0f);

        Assert.Equal(baseRect, layout.DestinationRect);
        Assert.Equal(0f, layout.RetreatFactor);
    }

    [Fact]
    public void Resolve_CenterOverlap_UsesStableFallbackDirection()
    {
        var resolver = new WebcamReactiveLayoutResolver(MakeSettings());
        var baseRect = new SKRect(96, 252, 288, 444);
        var center = new SKPoint(baseRect.MidX, baseRect.MidY);

        var layout = resolver.Resolve(baseRect, center, 1f);

        Assert.True(layout.RetreatFactor > 0f);
        Assert.True(layout.DestinationRect.Left > baseRect.Left);
        Assert.True(layout.DestinationRect.Top < baseRect.Top);
    }
}
