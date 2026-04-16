using ScreenStudio.Core.Models;
using ScreenStudio.Core.Editing;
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
        => CreateResolver(null, points);

    private static CursorPresentationResolver CreateResolver(ExportSettings? settings, params CursorPoint[] points)
        => CreateResolver(settings, null, points);

    private static CursorPresentationResolver CreateResolver(
        ExportSettings? settings,
        CursorVisibilityDocument? cursorVisibility,
        params CursorPoint[] points)
    {
        settings ??= MakeSettings();
        var smoother = new CursorSmoother(points, settings.CursorSmoothingTension, settings.CursorSmoothingEnabled);
        CursorVisibilityTimelineResolver? resolver = cursorVisibility is null ? null : new CursorVisibilityTimelineResolver(cursorVisibility);
        return new CursorPresentationResolver(points, smoother, settings, resolver);
    }

    [Fact]
    public void Resolve_EmptyEvents_ReturnsHiddenArrow()
    {
        var resolver = CreateResolver();

        var state = resolver.Resolve(2500);

        Assert.False(state.IsVisible);
        Assert.Equal(0f, state.Opacity);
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

    [Fact]
    public void Resolve_SmoothingDisabled_UsesRawSampledPosition()
    {
        var settings = MakeSettings();
        settings.CursorSmoothingEnabled = false;

        var resolver = CreateResolver(
            settings,
            new CursorPoint(0, 10, 20, "arrow"),
            new CursorPoint(100, 100, 200, "arrow"));

        var state = resolver.Resolve(50);

        Assert.Equal(10f, state.SourceX);
        Assert.Equal(20f, state.SourceY);
    }

    [Fact]
    public void Resolve_SmoothingEnabled_InterpolatesBetweenSamples()
    {
        var settings = MakeSettings();
        settings.CursorSmoothingEnabled = true;

        var resolver = CreateResolver(
            settings,
            new CursorPoint(0, 10, 20, "arrow"),
            new CursorPoint(100, 100, 200, "arrow"));

        var state = resolver.Resolve(50);

        Assert.InRange(state.SourceX, 11f, 99f);
        Assert.InRange(state.SourceY, 21f, 199f);
    }

    [Fact]
    public void Resolve_SmoothingDisabled_PreservesIdleHideFadeBehavior()
    {
        var settings = MakeSettings();
        settings.CursorSmoothingEnabled = false;

        var resolver = CreateResolver(
            settings,
            new CursorPoint(0, 100, 200, "arrow"),
            new CursorPoint(500, 100, 200, "arrow"),
            new CursorPoint(1000, 100, 200, "arrow"));

        Assert.Equal(1f, resolver.Resolve(1100).Opacity);
        Assert.InRange(resolver.Resolve(1290).Opacity, 0.3f, 0.7f);
        Assert.Equal(0f, resolver.Resolve(1500).Opacity);
    }

    [Fact]
    public void Resolve_HiddenRange_OverridesIdleShow()
    {
        var resolver = CreateResolver(
            MakeSettings(),
            new CursorVisibilityDocument
            {
                SourceDurationMs = 5_000,
                EditedDurationMs = 5_000,
                Ranges =
                [
                    new CursorVisibilityRange
                    {
                        Id = "hidden",
                        EditedStartMs = 1_000,
                        EditedEndMs = 2_000,
                    },
                ],
            },
            new CursorPoint(0, 100, 200, "arrow"),
            new CursorPoint(500, 130, 230, "arrow"));

        var state = resolver.Resolve(500, 1_500);

        Assert.False(state.IsVisible);
        Assert.Equal(0f, state.Opacity);
    }

    [Fact]
    public void Resolve_OutsideHiddenRange_PreservesIdleHideBehavior()
    {
        var resolver = CreateResolver(
            MakeSettings(),
            new CursorVisibilityDocument
            {
                SourceDurationMs = 5_000,
                EditedDurationMs = 5_000,
                Ranges =
                [
                    new CursorVisibilityRange
                    {
                        Id = "hidden",
                        EditedStartMs = 1_000,
                        EditedEndMs = 2_000,
                    },
                ],
            },
            new CursorPoint(0, 100, 200, "arrow"),
            new CursorPoint(500, 100, 200, "arrow"),
            new CursorPoint(1_000, 100, 200, "arrow"));

        Assert.Equal(1f, resolver.Resolve(1_100, 900).Opacity);
        Assert.Equal(0f, resolver.Resolve(1_500, 2_500).Opacity);
    }

    [Fact]
    public void Resolve_FirstVisibleFrameAfterHiddenRange_FadesIn()
    {
        var resolver = CreateResolver(
            MakeSettings(),
            new CursorVisibilityDocument
            {
                SourceDurationMs = 5_000,
                EditedDurationMs = 5_000,
                Ranges =
                [
                    new CursorVisibilityRange
                    {
                        Id = "hidden",
                        EditedStartMs = 1_000,
                        EditedEndMs = 2_000,
                    },
                ],
            },
            new CursorPoint(0, 100, 200, "arrow"),
            new CursorPoint(500, 130, 230, "arrow"));

        var immediatelyAfter = resolver.Resolve(500, 2_000);
        var midwayAfter = resolver.Resolve(500, 2_060);
        var completedAfter = resolver.Resolve(500, 2_120);

        Assert.False(immediatelyAfter.IsVisible);
        Assert.Equal(0f, immediatelyAfter.Opacity);
        Assert.True(midwayAfter.IsVisible);
        Assert.InRange(midwayAfter.Opacity, 0.45f, 0.55f);
        Assert.True(completedAfter.IsVisible);
        Assert.Equal(1f, completedAfter.Opacity);
    }

    [Fact]
    public void Resolve_FirstVisibleFrameAfterHiddenRange_PreservesContinuityWhenSessionHasTelemetry()
    {
        var resolver = CreateResolver(
            MakeSettings(),
            new CursorVisibilityDocument
            {
                SourceDurationMs = 5_000,
                EditedDurationMs = 5_000,
                Ranges =
                [
                    new CursorVisibilityRange
                    {
                        Id = "hidden",
                        EditedStartMs = 1_000,
                        EditedEndMs = 2_000,
                    },
                ],
            },
            new CursorPoint(1_000, 100, 200, "arrow"),
            new CursorPoint(1_500, 130, 230, "arrow"));

        var state = resolver.Resolve(2_500, 2_060);

        Assert.True(state.IsVisible);
        Assert.InRange(state.Opacity, 0.45f, 0.55f);
    }
}
