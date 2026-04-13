using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public class ExportAudioPlanBuilderTests
{
    [Fact]
    public void Build_BothTracksDisabled_ReturnsNoAudio()
    {
        var plan = AudioExportPlanBuilder.Build(
            CreateSessionData(systemAudioPath: "system.wav", micAudioPath: "mic.wav"),
            CreateTimeline(),
            new ExportSettings
            {
                SystemAudioEnabled = false,
                MicrophoneAudioEnabled = false,
            });

        Assert.False(plan.HasAudio);
        Assert.Empty(plan.Inputs);
    }

    [Fact]
    public void Build_SingleEnabledTrack_UsesSingleInputAndGain()
    {
        var plan = AudioExportPlanBuilder.Build(
            CreateSessionData(systemAudioPath: "system.wav", micAudioPath: null),
            CreateTimeline(),
            new ExportSettings
            {
                SystemAudioEnabled = true,
                SystemAudioGain = 1.5f,
                AudioPolishMode = AudioPolishMode.None,
            });

        Assert.True(plan.HasAudio);
        Assert.Single(plan.Inputs);
        Assert.Equal("system.wav", plan.Inputs[0].Path);
        Assert.Equal("sys_gain", plan.FinalLabel);
        Assert.Contains("volume=1.5", plan.FilterComplex);
    }

    [Fact]
    public void Build_NormalizedMode_UsesLoudnorm()
    {
        var plan = AudioExportPlanBuilder.Build(
            CreateSessionData(systemAudioPath: "system.wav", micAudioPath: "mic.wav"),
            CreateTimeline(),
            new ExportSettings
            {
                AudioPolishMode = AudioPolishMode.BalancedAndNormalized,
            });

        Assert.True(plan.HasAudio);
        Assert.Equal(2, plan.Inputs.Count);
        Assert.Equal("audio_polished", plan.FinalLabel);
        Assert.Contains("loudnorm=I=-16:LRA=11:TP=-1.5", plan.FilterComplex);
    }

    private static RecordingSessionData CreateSessionData(string? systemAudioPath, string? micAudioPath)
        => new()
        {
            SessionDir = "session",
            ScreenVideoPath = "screen.mp4",
            SystemAudioPath = systemAudioPath,
            MicAudioPath = micAudioPath,
            WebcamVideoPath = null,
            Metadata = new SessionMetadata
            {
                DurationMs = 5_000,
                ClockFrequency = 10_000_000,
                SystemAudioStartOffsetTicks = 0,
                MicAudioStartOffsetTicks = 5_000,
            },
            TimelineEdits = TimelineEditDocument.CreateDefault(5_000),
            ManualZoom = ManualZoomDocument.CreateDefault(5_000),
            WebcamLayout = WebcamLayoutDocument.CreateDefault(5_000, 5_000),
            CursorEvents = Array.Empty<ScreenStudio.Core.PostProcessing.CursorPoint>(),
            ClickEvents = Array.Empty<ScreenStudio.Core.PostProcessing.ClickEventData>(),
            KeyboardEvents = Array.Empty<KeyboardEventData>(),
        };

    private static CompiledTimeline CreateTimeline()
        => TimelineValidator.Compile(TimelineEditDocument.CreateDefault(5_000));
}
