using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.PostProcessing;

namespace ScreenStudio.Core.Tests;

public sealed class ZoomKeyframeGeneratorTests
{
    [Theory]
    [InlineData(ZoomAnimationSpeedPreset.Fast, 180d)]
    [InlineData(ZoomAnimationSpeedPreset.Balanced, 300d)]
    [InlineData(ZoomAnimationSpeedPreset.Slow, 420d)]
    public void ResolveTransitionDurationMs_UsesPresetMultipliers(ZoomAnimationSpeedPreset preset, double expectedMs)
    {
        var settings = CreateSettings();
        settings.ZoomTransitionDurationMs = 300;
        settings.ZoomAnimationSpeedPreset = preset;

        double actual = ZoomKeyframeGenerator.ResolveTransitionDurationMs(settings);

        Assert.Equal(expectedMs, actual, 3);
    }

    [Fact]
    public void ResolveTransitionDurationMs_InstantStyle_ReturnsZero()
    {
        var settings = CreateSettings();
        settings.ZoomAnimationStyle = ZoomAnimationStyle.Instant;

        Assert.Equal(0d, ZoomKeyframeGenerator.ResolveTransitionDurationMs(settings), 3);
    }

    [Fact]
    public void EvaluateZoomCurve_SnappyEntry_ReachesTargetFasterThanSmooth()
    {
        float smooth = ZoomKeyframeGenerator.EvaluateZoomCurve(ZoomAnimationStyle.Smooth, 0.5f, entering: true);
        float snappy = ZoomKeyframeGenerator.EvaluateZoomCurve(ZoomAnimationStyle.Snappy, 0.5f, entering: true);

        Assert.True(snappy > smooth);
    }

    [Fact]
    public void GetZoomState_InstantStyle_HasNoIntermediateRamp()
    {
        var settings = CreateSettings();
        settings.ZoomAnimationStyle = ZoomAnimationStyle.Instant;
        var generator = new ZoomKeyframeGenerator(
            [new ClickEventData(640, 360, "left", true, 1_000)],
            settings,
            new CursorSmoother([], settings.CursorSmoothingTension),
            1280,
            720);

        Assert.Equal(1f, generator.GetZoomState(999).Scale, 3);
        Assert.Equal(settings.ZoomLevel, generator.GetZoomState(1_000).Scale, 3);
        Assert.Equal(settings.ZoomLevel, generator.GetZoomState(1_200).Scale, 3);
        Assert.Equal(1f, generator.GetZoomState(1_001 + settings.ZoomHoldDurationMs).Scale, 3);
    }

    [Fact]
    public void AutoClickWindows_UsesEditedTimelineTime_WithNonDefaultSettings()
    {
        var settings = CreateSettings();
        settings.ZoomAnimationStyle = ZoomAnimationStyle.Snappy;
        settings.ZoomAnimationSpeedPreset = ZoomAnimationSpeedPreset.Slow;

        var timeline = new TimelineEditDocument
        {
            SourceDurationMs = 8_000,
            Segments =
            [
                new TimelineSegment { SourceStartMs = 0, SourceEndMs = 2_000, SpeedFactor = 1.0 },
                new TimelineSegment { SourceStartMs = 2_000, SourceEndMs = 6_000, SpeedFactor = 2.0 },
            ],
        };

        var mapper = new TimelineMapper(TimelineValidator.Compile(timeline));
        var generator = new ZoomKeyframeGenerator(
            [new ClickEventData(800, 200, "left", true, 4_000)],
            manualZoom: null,
            settings,
            new CursorSmoother([], settings.CursorSmoothingTension),
            mapper,
            sourceWidth: 1000,
            sourceHeight: 1000);

        var zoom = generator.GetZoomState(3_000);

        Assert.True(zoom.Scale > 1f);
        Assert.Equal(800, zoom.FocusX, 3);
        Assert.Equal(200, zoom.FocusY, 3);
    }

    private static ExportSettings CreateSettings()
        => new()
        {
            ZoomEnabled = true,
            ZoomLevel = 1.8f,
            ZoomHoldDurationMs = 400,
            ZoomTransitionDurationMs = 300,
        };
}
