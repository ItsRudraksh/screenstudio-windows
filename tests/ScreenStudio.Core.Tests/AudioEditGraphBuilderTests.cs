using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Tests;

public class AudioEditGraphBuilderTests
{
    [Fact]
    public void Build_SingleTrack_CreatesTrimTempoConcatGraph()
    {
        var timeline = TimelineValidator.Compile(new TimelineEditDocument
        {
            SourceDurationMs = 10_000,
            Segments =
            [
                new TimelineSegment { SourceStartMs = 0, SourceEndMs = 2_000, SpeedFactor = 1.0 },
                new TimelineSegment { SourceStartMs = 4_000, SourceEndMs = 8_000, SpeedFactor = 2.0 },
            ],
        });

        var graph = AudioEditGraphBuilder.Build(
            timeline,
            [new AudioTrackGraphInput(1, 0, 1.0, "sys", AudioInputTimingMode.SourceTimeline)],
            AudioPolishMode.None);

        Assert.True(graph.HasAudio);
        Assert.Equal("sys_gain", graph.FinalLabel);
        Assert.Contains("[1:a]atrim=start=0:end=2", graph.FilterComplex);
        Assert.Contains("atempo=2", graph.FilterComplex);
        Assert.Contains("concat=n=2:v=0:a=1[sys_out]", graph.FilterComplex);
        Assert.Contains("[sys_out]volume=1[sys_gain]", graph.FilterComplex);
    }

    [Fact]
    public void Build_MixedTracks_AppliesOffsetsBeforeMix()
    {
        var timeline = TimelineValidator.Compile(new TimelineEditDocument
        {
            SourceDurationMs = 6_000,
            Segments =
            [
                new TimelineSegment { SourceStartMs = 0, SourceEndMs = 3_000, SpeedFactor = 1.0 },
            ],
        });

        var graph = AudioEditGraphBuilder.Build(
            timeline,
            [
                new AudioTrackGraphInput(1, 0, 0.75, "sys", AudioInputTimingMode.SourceTimeline),
                new AudioTrackGraphInput(2, 1_000, 1.25, "mic", AudioInputTimingMode.SourceTimeline),
            ],
            AudioPolishMode.Balanced);

        Assert.True(graph.HasAudio);
        Assert.Equal("amix_out", graph.FinalLabel);
        Assert.Contains("[1:a]atrim=start=0:end=3", graph.FilterComplex);
        Assert.Contains("[2:a]atrim=start=0:end=2", graph.FilterComplex);
        Assert.Contains("[sys_out]volume=0.75[sys_gain]", graph.FilterComplex);
        Assert.Contains("[mic_out]volume=1.25[mic_gain]", graph.FilterComplex);
        Assert.Contains("amix=inputs=2:duration=longest:dropout_transition=0:normalize=1[amix_out]", graph.FilterComplex);
    }

    [Fact]
    public void Build_SegmentedSourceTimelineTrack_ClampsFragmentsToValidSourceWindow()
    {
        var timeline = TimelineValidator.Compile(new TimelineEditDocument
        {
            SourceDurationMs = 5_000,
            Segments =
            [
                new TimelineSegment { SourceStartMs = 0, SourceEndMs = 5_000, SpeedFactor = 1.0 },
            ],
        });

        var graph = AudioEditGraphBuilder.Build(
            timeline,
            [
                new AudioTrackGraphInput(
                    1,
                    2_500,
                    1.0,
                    "sys",
                    AudioInputTimingMode.SourceTimeline,
                    ValidSourceStartMs: 2_500,
                    ValidSourceEndMs: 5_000),
            ],
            AudioPolishMode.None);

        Assert.True(graph.HasAudio);
        Assert.Contains("[1:a]atrim=start=0:end=2.5", graph.FilterComplex);
        Assert.DoesNotContain("atrim=start=0:end=5", graph.FilterComplex);
    }

    [Fact]
    public void Build_SegmentedSourceTimelineTrack_AppliesEditedPlacementDelay()
    {
        var timeline = TimelineValidator.Compile(new TimelineEditDocument
        {
            SourceDurationMs = 5_000,
            Segments =
            [
                new TimelineSegment { SourceStartMs = 0, SourceEndMs = 2_500, SpeedFactor = 1.0 },
                new TimelineSegment { SourceStartMs = 2_500, SourceEndMs = 5_000, SpeedFactor = 1.0 },
            ],
        });

        var graph = AudioEditGraphBuilder.Build(
            timeline,
            [
                new AudioTrackGraphInput(
                    1,
                    2_500,
                    1.0,
                    "sys",
                    AudioInputTimingMode.SourceTimeline,
                    ValidSourceStartMs: 2_500,
                    ValidSourceEndMs: 5_000,
                    PlacementEditedStartMs: 2_500),
            ],
            AudioPolishMode.None);

        Assert.True(graph.HasAudio);
        Assert.Equal("sys_placed", graph.FinalLabel);
        Assert.Contains("[sys_out]volume=1[sys_gain]", graph.FilterComplex);
        Assert.Contains("[sys_gain]adelay=2500:all=1[sys_placed]", graph.FilterComplex);
    }

    [Fact]
    public void Build_TrackOutsideEditedRange_ReturnsNoAudio()
    {
        var timeline = TimelineValidator.Compile(new TimelineEditDocument
        {
            SourceDurationMs = 2_000,
            Segments =
            [
                new TimelineSegment { SourceStartMs = 0, SourceEndMs = 1_000, SpeedFactor = 1.0 },
            ],
        });

        var graph = AudioEditGraphBuilder.Build(
            timeline,
            [new AudioTrackGraphInput(1, 5_000, 1.0, "sys", AudioInputTimingMode.SourceTimeline)],
            AudioPolishMode.None);

        Assert.False(graph.HasAudio);
    }

    [Fact]
    public void Build_NormalizedMix_AppendsLoudnorm()
    {
        var timeline = TimelineValidator.Compile(new TimelineEditDocument
        {
            SourceDurationMs = 4_000,
            Segments =
            [
                new TimelineSegment { SourceStartMs = 0, SourceEndMs = 4_000, SpeedFactor = 1.0 },
            ],
        });

        var graph = AudioEditGraphBuilder.Build(
            timeline,
            [
                new AudioTrackGraphInput(1, 0, 1.0, "sys", AudioInputTimingMode.SourceTimeline),
                new AudioTrackGraphInput(2, 0, 1.0, "mic", AudioInputTimingMode.SourceTimeline),
            ],
            AudioPolishMode.BalancedAndNormalized);

        Assert.True(graph.HasAudio);
        Assert.Equal("audio_polished", graph.FinalLabel);
        Assert.Contains("[amix_out]loudnorm=I=-16:LRA=11:TP=-1.5[audio_polished]", graph.FilterComplex);
    }

    [Fact]
    public void Build_BackgroundMusicTrack_UsesEditedDurationAndGain()
    {
        var timeline = TimelineValidator.Compile(new TimelineEditDocument
        {
            SourceDurationMs = 4_000,
            Segments =
            [
                new TimelineSegment { SourceStartMs = 0, SourceEndMs = 4_000, SpeedFactor = 2.0 },
            ],
        });

        var graph = AudioEditGraphBuilder.Build(
            timeline,
            [new AudioTrackGraphInput(1, 0, 0.6, "bgm", AudioInputTimingMode.EditedTimelineLooping)],
            AudioPolishMode.None);

        Assert.True(graph.HasAudio);
        Assert.Equal("bgm_gain", graph.FinalLabel);
        Assert.Contains("[1:a]atrim=start=0:end=2", graph.FilterComplex);
        Assert.Contains("[bgm_out]volume=0.6[bgm_gain]", graph.FilterComplex);
    }

    [Fact]
    public void Build_SourceTimelineTrack_WithSegmentVolume_SplitsFragmentsBeforeConcat()
    {
        var timeline = TimelineValidator.Compile(TimelineEditDocument.CreateDefault(4_000));

        var graph = AudioEditGraphBuilder.Build(
            timeline,
            [new AudioTrackGraphInput(
                1,
                0,
                0.75,
                "sys",
                AudioInputTimingMode.SourceTimeline,
                SegmentVolumeRanges:
                [
                    new SegmentVolumeRange { Id = "duck", EditedStartMs = 1_000, EditedEndMs = 2_000, Gain = 0.5 },
                    new SegmentVolumeRange { Id = "boost", EditedStartMs = 2_000, EditedEndMs = 3_000, Gain = 1.25 },
                ])],
            AudioPolishMode.None);

        Assert.True(graph.HasAudio);
        Assert.Contains("[1:a]atrim=start=0:end=1", graph.FilterComplex);
        Assert.Contains("[1:a]atrim=start=1:end=2", graph.FilterComplex);
        Assert.Contains("[1:a]atrim=start=2:end=3", graph.FilterComplex);
        Assert.Contains("[1:a]atrim=start=3:end=4", graph.FilterComplex);
        Assert.Contains("volume=0.5", graph.FilterComplex);
        Assert.Contains("volume=1.25", graph.FilterComplex);
        Assert.Contains("concat=n=4:v=0:a=1[sys_out]", graph.FilterComplex);
        Assert.Contains("[sys_out]volume=0.75[sys_gain]", graph.FilterComplex);
    }

    [Fact]
    public void Build_SegmentVolume_OnSpeedAdjustedSegment_MapsEditedBoundariesBackToSource()
    {
        var timeline = TimelineValidator.Compile(new TimelineEditDocument
        {
            SourceDurationMs = 4_000,
            Segments =
            [
                new TimelineSegment { SourceStartMs = 0, SourceEndMs = 4_000, SpeedFactor = 2.0 },
            ],
        });

        var graph = AudioEditGraphBuilder.Build(
            timeline,
            [new AudioTrackGraphInput(
                1,
                0,
                1.0,
                "sys",
                AudioInputTimingMode.SourceTimeline,
                SegmentVolumeRanges:
                [
                    new SegmentVolumeRange { Id = "focus", EditedStartMs = 500, EditedEndMs = 1_500, Gain = 0.5 },
                ])],
            AudioPolishMode.None);

        Assert.True(graph.HasAudio);
        Assert.Contains("[1:a]atrim=start=0:end=1", graph.FilterComplex);
        Assert.Contains("[1:a]atrim=start=1:end=3", graph.FilterComplex);
        Assert.Contains("[1:a]atrim=start=3:end=4", graph.FilterComplex);
        Assert.Contains("volume=0.5", graph.FilterComplex);
        Assert.Contains("concat=n=3:v=0:a=1[sys_out]", graph.FilterComplex);
    }

    [Fact]
    public void Build_ClickTrack_CreatesDelayedOneShots()
    {
        var timeline = TimelineValidator.Compile(TimelineEditDocument.CreateDefault(5_000));

        var graph = AudioEditGraphBuilder.Build(
            timeline,
            [new AudioTrackGraphInput(
                1,
                0,
                1.2,
                "click",
                AudioInputTimingMode.EditedTimelineOneShot,
                [250.0, 1_250.0])],
            AudioPolishMode.None);

        Assert.True(graph.HasAudio);
        Assert.Equal("click_gain", graph.FinalLabel);
        Assert.Contains("adelay=250:all=1[click0]", graph.FilterComplex);
        Assert.Contains("adelay=1250:all=1[click1]", graph.FilterComplex);
        Assert.Contains("amix=inputs=2:duration=longest:dropout_transition=0:normalize=0[click_out]", graph.FilterComplex);
        Assert.Contains("[click_out]volume=1.2[click_gain]", graph.FilterComplex);
    }
}
