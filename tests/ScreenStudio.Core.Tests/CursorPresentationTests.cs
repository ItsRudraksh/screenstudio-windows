using ScreenStudio.Core.Models;
using ScreenStudio.Core.PostProcessing;

namespace ScreenStudio.Core.Tests;

public class CursorPresentationTests
{
    private static ExportSettings MakeSettings() => new()
    {
        CursorIdleHideEnabled = true,
        CursorIdleDelayMs = 1200,
        CursorIdleFadeOutMs = 180,
        CursorIdleFadeInMs = 120,
    };

    private static CursorPresentationResolver CreateResolver(params CursorPoint[] points)
    {
        var settings = MakeSettings();
        var smoother = new CursorSmoother(points, settings.CursorSmoothingTension);
        return new CursorPresentationResolver(points, smoother, settings);
    }

    [Fact]
    public void Resolve_EmptyEvents_ReturnsVisibleArrow()
    {
        var resolver = CreateResolver();

        var state = resolver.Resolve(2500);

        Assert.True(state.IsVisible);
        Assert.Equal(1f, state.Opacity);
        Assert.Equal("arrow", state.CursorType);
    }

    [Fact]
    public void Resolve_StationaryCursor_FadesOutAfterDelay()
    {
        var resolver = CreateResolver(
            new CursorPoint(0, 100, 200, "arrow"),
            new CursorPoint(500, 100, 200, "arrow"),
            new CursorPoint(1000, 100, 200, "arrow"));

        Assert.Equal(1f, resolver.Resolve(1100).Opacity);
        Assert.InRange(resolver.Resolve(1290).Opacity, 0.3f, 0.7f);
        Assert.Equal(0f, resolver.Resolve(1500).Opacity);
        Assert.False(resolver.Resolve(1500).IsVisible);
    }

    [Fact]
    public void Resolve_MovementAfterHidden_FadesBackIn()
    {
        var resolver = CreateResolver(
            new CursorPoint(0, 100, 200, "arrow"),
            new CursorPoint(500, 100, 200, "arrow"),
            new CursorPoint(2000, 130, 220, "arrow"));

        Assert.Equal(0f, resolver.Resolve(1500).Opacity);
        Assert.InRange(resolver.Resolve(2050).Opacity, 0.1f, 0.9f);
        Assert.Equal(1f, resolver.Resolve(2200).Opacity);
    }

    [Fact]
    public void Resolve_CursorTypeChange_ResetsIdle()
    {
        var resolver = CreateResolver(
            new CursorPoint(0, 100, 200, "arrow"),
            new CursorPoint(500, 100, 200, "arrow"),
            new CursorPoint(1300, 100, 200, "ibeam"));

        Assert.InRange(resolver.Resolve(1290).Opacity, 0.3f, 0.7f);

        var state = resolver.Resolve(1450);
        Assert.Equal("ibeam", state.CursorType);
        Assert.True(state.IsVisible);
        Assert.Equal(1f, state.Opacity);
    }
}
