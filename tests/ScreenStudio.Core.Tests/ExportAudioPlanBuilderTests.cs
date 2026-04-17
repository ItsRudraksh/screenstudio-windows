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
        Assert.Equal(AudioExportInputRole.SystemAudio, plan.Inputs[0].Role);
        Assert.Equal(AudioInputTimingMode.SourceTimeline, plan.Inputs[0].TimingMode);
    }

    [Fact]
    public void Build_SourceTimelineInputs_CarrySegmentVolumeRanges_AndOverlayInputsDoNot()
    {
        string musicPath = CreateTempAudioFile();
        try
        {
            var session = CreateSessionData(
                systemAudioPath: "system.wav",
                micAudioPath: "mic.wav",
                segmentVolume: new SegmentVolumeDocument
                {
                    SourceDurationMs = 5_000,
                    EditedDurationMs = 5_000,
                    Ranges =
                    [
                        new SegmentVolumeRange { Id = "duck", EditedStartMs = 1_000, EditedEndMs = 2_000, Gain = 0.5 },
                    ],
                });

            var plan = AudioExportPlanBuilder.Build(
                session,
                CreateTimeline(),
                new ExportSettings
                {
                    BackgroundMusicEnabled = true,
                    BackgroundMusicPath = musicPath,
                });

            Assert.Equal(3, plan.Inputs.Count);
            Assert.NotNull(plan.Inputs[0].SegmentVolumeRanges);
            Assert.NotNull(plan.Inputs[1].SegmentVolumeRanges);
            Assert.Single(plan.Inputs[0].SegmentVolumeRanges!);
            Assert.Single(plan.Inputs[1].SegmentVolumeRanges!);
            Assert.Null(plan.Inputs[2].SegmentVolumeRanges);
        }
        finally
        {
            File.Delete(musicPath);
        }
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

    [Fact]
    public void Build_BackgroundMusicEnabled_AddsLoopingEditedTimelineInput()
    {
        string musicPath = CreateTempAudioFile();
        try
        {
            var plan = AudioExportPlanBuilder.Build(
                CreateSessionData(systemAudioPath: null, micAudioPath: null),
                CreateTimeline(),
                new ExportSettings
                {
                    BackgroundMusicEnabled = true,
                    BackgroundMusicPath = musicPath,
                    BackgroundMusicGain = 0.7f,
                });

            Assert.True(plan.HasAudio);
            Assert.Single(plan.Inputs);
            Assert.Equal(AudioExportInputRole.BackgroundMusic, plan.Inputs[0].Role);
            Assert.Equal(AudioInputTimingMode.EditedTimelineLooping, plan.Inputs[0].TimingMode);
            Assert.True(plan.Inputs[0].LoopEnabled);
            Assert.Equal("bgm_gain", plan.FinalLabel);
            Assert.Contains("[1:a]atrim=start=0:end=5", plan.FilterComplex);
        }
        finally
        {
            File.Delete(musicPath);
        }
    }

    [Fact]
    public void Build_ImportedPrimaryAudioAvailable_AddsPrimaryVideoAsSourceTimelineAudio()
    {
        var session = CreateSessionData(systemAudioPath: null, micAudioPath: null);
        session = new RecordingSessionData
        {
            SessionDir = session.SessionDir,
            ScreenVideoPath = "imported-primary.mp4",
            SystemAudioPath = session.SystemAudioPath,
            MicAudioPath = session.MicAudioPath,
            WebcamVideoPath = session.WebcamVideoPath,
            Media = session.Media,
            Capabilities = new ResolvedSessionCapabilities
            {
                HasImportedMedia = true,
                HasMediaSourceManifest = true,
                SupportsContinuousPrimaryVideo = true,
            },
            Metadata = new SessionMetadata
            {
                Width = 1920,
                Height = 1080,
                TargetFps = 60,
                TotalFrames = 300,
                DurationMs = 5_000,
                ImportedPrimaryAudioAvailable = true,
            },
            InitialExportSettings = session.InitialExportSettings,
            RecordingRegion = session.RecordingRegion,
            RecordingCaptureIntent = session.RecordingCaptureIntent,
            TimelineEdits = session.TimelineEdits,
            ManualZoom = session.ManualZoom,
            WebcamLayout = session.WebcamLayout,
            CursorVisibility = session.CursorVisibility,
            SegmentVolume = session.SegmentVolume,
            CursorEvents = session.CursorEvents,
            ClickEvents = session.ClickEvents,
            KeyboardEvents = session.KeyboardEvents,
        };

        var plan = AudioExportPlanBuilder.Build(
            session,
            CreateTimeline(),
            new ExportSettings());

        Assert.True(plan.HasAudio);
        var input = Assert.Single(plan.Inputs);
        Assert.Equal("imported-primary.mp4", input.Path);
        Assert.Equal("src", input.LabelPrefix);
        Assert.Equal(AudioExportInputRole.ImportedPrimaryAudio, input.Role);
        Assert.Equal(AudioInputTimingMode.SourceTimeline, input.TimingMode);
    }

    [Fact]
    public void Build_SegmentedSystemAndMicAudio_AddsPerSpanInputs()
    {
        var session = CreateSessionData(
            systemAudioPath: null,
            micAudioPath: null,
            segmentedSystemAudio: true,
            segmentedMicAudio: true,
            segmentedPrimaryVideo: true);

        var plan = AudioExportPlanBuilder.Build(
            session,
            CreateTimeline(),
            new ExportSettings
            {
                SystemAudioEnabled = true,
                MicrophoneAudioEnabled = true,
            });

        Assert.True(plan.HasAudio);
        Assert.Equal(4, plan.Inputs.Count);
        Assert.Equal(0, plan.Inputs[0].OffsetMs, 3);
        Assert.Equal(2500, plan.Inputs[1].OffsetMs, 3);
        Assert.Equal(0, plan.Inputs[2].OffsetMs, 3);
        Assert.Equal(2500, plan.Inputs[3].OffsetMs, 3);
        Assert.NotNull(plan.Inputs[0].ValidSourceStartMs);
        Assert.NotNull(plan.Inputs[0].ValidSourceEndMs);
        Assert.NotNull(plan.Inputs[1].ValidSourceStartMs);
        Assert.NotNull(plan.Inputs[1].ValidSourceEndMs);
        Assert.NotNull(plan.Inputs[2].ValidSourceStartMs);
        Assert.NotNull(plan.Inputs[2].ValidSourceEndMs);
        Assert.NotNull(plan.Inputs[3].ValidSourceStartMs);
        Assert.NotNull(plan.Inputs[3].ValidSourceEndMs);
        Assert.Equal(0, plan.Inputs[0].ValidSourceStartMs!.Value, 3);
        Assert.Equal(2500, plan.Inputs[0].ValidSourceEndMs!.Value, 3);
        Assert.Equal(2500, plan.Inputs[1].ValidSourceStartMs!.Value, 3);
        Assert.Equal(5000, plan.Inputs[1].ValidSourceEndMs!.Value, 3);
        Assert.Equal(0, plan.Inputs[2].ValidSourceStartMs!.Value, 3);
        Assert.Equal(2500, plan.Inputs[2].ValidSourceEndMs!.Value, 3);
        Assert.Equal(2500, plan.Inputs[3].ValidSourceStartMs!.Value, 3);
        Assert.Equal(5000, plan.Inputs[3].ValidSourceEndMs!.Value, 3);
        Assert.Equal(0, plan.Inputs[0].PlacementEditedStartMs!.Value, 3);
        Assert.Equal(2500, plan.Inputs[1].PlacementEditedStartMs!.Value, 3);
        Assert.Equal(0, plan.Inputs[2].PlacementEditedStartMs!.Value, 3);
        Assert.Equal(2500, plan.Inputs[3].PlacementEditedStartMs!.Value, 3);
    }

    [Fact]
    public void Build_SegmentedPrimaryImportedAudio_AddsPerSpanSourceTimelineAudio()
    {
        var session = CreateSessionData(systemAudioPath: null, micAudioPath: null, segmentedPrimaryVideo: true);
        session = new RecordingSessionData
        {
            SessionDir = session.SessionDir,
            ScreenVideoPath = session.ScreenVideoPath,
            SystemAudioPath = session.SystemAudioPath,
            MicAudioPath = session.MicAudioPath,
            WebcamVideoPath = session.WebcamVideoPath,
            Media = session.Media,
            Capabilities = new ResolvedSessionCapabilities
            {
                HasImportedMedia = true,
                HasMediaSourceManifest = true,
                SupportsSegmentedPrimaryVideo = true,
            },
            Metadata = new SessionMetadata
            {
                DurationMs = 5_000,
                ClockFrequency = 10_000_000,
                ImportedPrimaryAudioAvailable = true,
            },
            InitialExportSettings = session.InitialExportSettings,
            RecordingRegion = session.RecordingRegion,
            RecordingCaptureIntent = session.RecordingCaptureIntent,
            RecordingRuntime = session.RecordingRuntime,
            Spans = session.Spans,
            TimelineEdits = session.TimelineEdits,
            ManualZoom = session.ManualZoom,
            WebcamLayout = session.WebcamLayout,
            CursorVisibility = session.CursorVisibility,
            SegmentVolume = session.SegmentVolume,
            CursorEvents = session.CursorEvents,
            ClickEvents = session.ClickEvents,
            KeyboardEvents = session.KeyboardEvents,
        };

        var plan = AudioExportPlanBuilder.Build(
            session,
            CreateTimeline(),
            new ExportSettings());

        Assert.True(plan.HasAudio);
        Assert.Equal(2, plan.Inputs.Count);
        Assert.Equal("media\\screen\\segment-001.mp4", plan.Inputs[0].Path);
        Assert.Equal(0, plan.Inputs[0].OffsetMs, 3);
        Assert.Equal("media\\screen\\segment-002.mp4", plan.Inputs[1].Path);
        Assert.Equal(2500, plan.Inputs[1].OffsetMs, 3);
        Assert.Equal(0, plan.Inputs[0].PlacementEditedStartMs!.Value, 3);
        Assert.Equal(2500, plan.Inputs[1].PlacementEditedStartMs!.Value, 3);
    }

    [Fact]
    public void Build_SegmentedSpanAudio_MapsPlacementToEditedTimelineAfterEarlierCuts()
    {
        var session = CreateSessionData(
            systemAudioPath: null,
            micAudioPath: null,
            segmentedSystemAudio: true,
            segmentedPrimaryVideo: true);
        var timeline = TimelineValidator.Compile(new TimelineEditDocument
        {
            SourceDurationMs = 5_000,
            Segments =
            [
                new TimelineSegment { SourceStartMs = 1_000, SourceEndMs = 5_000, SpeedFactor = 1.0 },
            ],
        });

        var plan = AudioExportPlanBuilder.Build(
            session,
            timeline,
            new ExportSettings
            {
                SystemAudioEnabled = true,
                MicrophoneAudioEnabled = false,
            });

        Assert.True(plan.HasAudio);
        Assert.Equal(2, plan.Inputs.Count);
        Assert.Equal(0, plan.Inputs[0].PlacementEditedStartMs!.Value, 3);
        Assert.Equal(1_500, plan.Inputs[1].PlacementEditedStartMs!.Value, 3);
    }

    [Fact]
    public void Build_ClickSoundsEnabled_MapsOnlyDownEventsInRetainedRegions()
    {
        string clickPath = CreateTempAudioFile();
        try
        {
            var session = CreateSessionData(
                systemAudioPath: null,
                micAudioPath: null,
                clickEvents:
                [
                    new ScreenStudio.Core.PostProcessing.ClickEventData(10, 10, "left", true, 500),
                    new ScreenStudio.Core.PostProcessing.ClickEventData(10, 10, "left", false, 520),
                    new ScreenStudio.Core.PostProcessing.ClickEventData(10, 10, "left", true, 2_500),
                    new ScreenStudio.Core.PostProcessing.ClickEventData(10, 10, "left", true, 4_500),
                ]);

            var timeline = TimelineValidator.Compile(new TimelineEditDocument
            {
                SourceDurationMs = 5_000,
                Segments =
                [
                    new TimelineSegment { SourceStartMs = 0, SourceEndMs = 1_000, SpeedFactor = 1.0 },
                    new TimelineSegment { SourceStartMs = 4_000, SourceEndMs = 5_000, SpeedFactor = 2.0 },
                ],
            });

            var plan = AudioExportPlanBuilder.Build(
                session,
                timeline,
                new ExportSettings
                {
                    ClickSoundsEnabled = true,
                    ClickSoundGain = 1.4f,
                },
                clickPath);

            Assert.True(plan.HasAudio);
            var clickInput = Assert.Single(plan.Inputs);
            Assert.Equal(AudioExportInputRole.ClickSounds, clickInput.Role);
            Assert.Equal(AudioInputTimingMode.EditedTimelineOneShot, clickInput.TimingMode);
            Assert.Equal(2, clickInput.TriggerOffsetsMs!.Count);
            Assert.Equal(500, clickInput.TriggerOffsetsMs[0], 3);
            Assert.Equal(1_250, clickInput.TriggerOffsetsMs[1], 3);
            Assert.Contains("[click_out]volume=1.4[click_gain]", plan.FilterComplex);
        }
        finally
        {
            File.Delete(clickPath);
        }
    }

    [Fact]
    public void Build_MissingBackgroundMusic_SoftFailsWithWarning()
    {
        var plan = AudioExportPlanBuilder.Build(
            CreateSessionData(systemAudioPath: "system.wav", micAudioPath: null),
            CreateTimeline(),
            new ExportSettings
            {
                SystemAudioEnabled = true,
                BackgroundMusicEnabled = true,
                BackgroundMusicPath = @"C:\missing-audio-file.wav",
            });

        Assert.True(plan.HasAudio);
        Assert.Single(plan.Inputs);
        Assert.NotEmpty(plan.Warnings!);
        Assert.Contains("Background music was skipped", plan.Warnings![0]);
    }

    [Fact]
    public void Build_MusicOnlyAndClickOnlyPlans_ReportAudio()
    {
        string tempPath = CreateTempAudioFile();
        try
        {
            var musicOnly = AudioExportPlanBuilder.Build(
                CreateSessionData(systemAudioPath: null, micAudioPath: null),
                CreateTimeline(),
                new ExportSettings
                {
                    BackgroundMusicEnabled = true,
                    BackgroundMusicPath = tempPath,
                });

            var clickSession = CreateSessionData(
                systemAudioPath: null,
                micAudioPath: null,
                clickEvents:
                [
                    new ScreenStudio.Core.PostProcessing.ClickEventData(10, 10, "left", true, 500),
                ]);

            var clickOnly = AudioExportPlanBuilder.Build(
                clickSession,
                CreateTimeline(),
                new ExportSettings
                {
                    ClickSoundsEnabled = true,
                },
                tempPath);

            Assert.True(musicOnly.HasAudio);
            Assert.True(clickOnly.HasAudio);
        }
        finally
        {
            File.Delete(tempPath);
        }
    }

    private static RecordingSessionData CreateSessionData(
        string? systemAudioPath,
        string? micAudioPath,
        ScreenStudio.Core.PostProcessing.ClickEventData[]? clickEvents = null,
        SegmentVolumeDocument? segmentVolume = null,
        bool segmentedPrimaryVideo = false,
        bool segmentedSystemAudio = false,
        bool segmentedMicAudio = false)
        => new()
        {
            SessionDir = "session",
            ScreenVideoPath = "screen.mp4",
            SystemAudioPath = systemAudioPath,
            MicAudioPath = micAudioPath,
            WebcamVideoPath = null,
            Media = new ResolvedSessionMedia
            {
                SessionDir = "session",
                Capabilities = new ResolvedSessionCapabilities
                {
                    SupportsContinuousPrimaryVideo = !segmentedPrimaryVideo,
                    SupportsContinuousSystemAudio = systemAudioPath is not null,
                    SupportsContinuousMicAudio = micAudioPath is not null,
                    SupportsSegmentedPrimaryVideo = segmentedPrimaryVideo,
                    SupportsSegmentedSystemAudio = segmentedSystemAudio,
                    SupportsSegmentedMicAudio = segmentedMicAudio,
                },
                Sources =
                [
                    new ResolvedSessionMediaSource
                    {
                        Id = "screen-recording",
                        Role = SessionMediaSourceResolver.ScreenRole,
                        Origin = SessionMediaSourceResolver.RecordedOrigin,
                        Segments = segmentedPrimaryVideo
                            ? [
                                new ResolvedSessionMediaSegment
                                {
                                    Id = "screen-recording-segment-001",
                                    RelativePath = "media\\screen\\segment-001.mp4",
                                    FullPath = "media\\screen\\segment-001.mp4",
                                    Exists = true,
                                    StartMs = 0,
                                    DurationMs = 2500,
                                },
                                new ResolvedSessionMediaSegment
                                {
                                    Id = "screen-recording-segment-002",
                                    RelativePath = "media\\screen\\segment-002.mp4",
                                    FullPath = "media\\screen\\segment-002.mp4",
                                    Exists = true,
                                    StartMs = 2500,
                                    DurationMs = 2500,
                                },
                            ]
                            : [
                                new ResolvedSessionMediaSegment
                                {
                                    Id = "screen-recording-segment-001",
                                    RelativePath = "screen.mp4",
                                    FullPath = "screen.mp4",
                                    Exists = true,
                                    StartMs = 0,
                                    DurationMs = 5000,
                                },
                            ],
                    },
                    new ResolvedSessionMediaSource
                    {
                        Id = "system-audio-recording",
                        Role = SessionMediaSourceResolver.SystemAudioRole,
                        Origin = SessionMediaSourceResolver.RecordedOrigin,
                        Segments = segmentedSystemAudio
                            ? [
                                new ResolvedSessionMediaSegment
                                {
                                    Id = "system-audio-recording-segment-001",
                                    RelativePath = "media\\system-audio\\segment-001.wav",
                                    FullPath = "media\\system-audio\\segment-001.wav",
                                    Exists = true,
                                    StartMs = 0,
                                    DurationMs = 2500,
                                },
                                new ResolvedSessionMediaSegment
                                {
                                    Id = "system-audio-recording-segment-002",
                                    RelativePath = "media\\system-audio\\segment-002.wav",
                                    FullPath = "media\\system-audio\\segment-002.wav",
                                    Exists = true,
                                    StartMs = 2500,
                                    DurationMs = 2500,
                                },
                            ]
                            : Array.Empty<ResolvedSessionMediaSegment>(),
                    },
                    new ResolvedSessionMediaSource
                    {
                        Id = "microphone-audio-recording",
                        Role = SessionMediaSourceResolver.MicrophoneAudioRole,
                        Origin = SessionMediaSourceResolver.RecordedOrigin,
                        Segments = segmentedMicAudio
                            ? [
                                new ResolvedSessionMediaSegment
                                {
                                    Id = "microphone-audio-recording-segment-001",
                                    RelativePath = "media\\microphone-audio\\segment-001.wav",
                                    FullPath = "media\\microphone-audio\\segment-001.wav",
                                    Exists = true,
                                    StartMs = 0,
                                    DurationMs = 2500,
                                },
                                new ResolvedSessionMediaSegment
                                {
                                    Id = "microphone-audio-recording-segment-002",
                                    RelativePath = "media\\microphone-audio\\segment-002.wav",
                                    FullPath = "media\\microphone-audio\\segment-002.wav",
                                    Exists = true,
                                    StartMs = 2500,
                                    DurationMs = 2500,
                                },
                            ]
                            : Array.Empty<ResolvedSessionMediaSegment>(),
                    },
                ],
            },
            Capabilities = new ResolvedSessionCapabilities
            {
                SupportsContinuousPrimaryVideo = !segmentedPrimaryVideo,
                SupportsContinuousSystemAudio = systemAudioPath is not null,
                SupportsContinuousMicAudio = micAudioPath is not null,
                SupportsSegmentedPrimaryVideo = segmentedPrimaryVideo,
                SupportsSegmentedSystemAudio = segmentedSystemAudio,
                SupportsSegmentedMicAudio = segmentedMicAudio,
            },
            Spans = segmentedPrimaryVideo
                ? [
                    new RecordingSessionSpanData
                    {
                        Id = "span-001",
                        StartOffsetMs = 0,
                        DurationMs = 2500,
                        PrimaryVideoSourceId = "screen-recording",
                        PrimaryVideoSegmentId = "screen-recording-segment-001",
                        PrimaryVideoPath = "media\\screen\\segment-001.mp4",
                        SystemAudioPath = segmentedSystemAudio ? "media\\system-audio\\segment-001.wav" : null,
                        SystemAudioSourceId = segmentedSystemAudio ? "system-audio-recording" : null,
                        SystemAudioSegmentId = segmentedSystemAudio ? "system-audio-recording-segment-001" : null,
                        SystemAudioStartOffsetMs = segmentedSystemAudio ? 0 : null,
                        MicrophoneAudioPath = segmentedMicAudio ? "media\\microphone-audio\\segment-001.wav" : null,
                        MicrophoneAudioSourceId = segmentedMicAudio ? "microphone-audio-recording" : null,
                        MicrophoneAudioSegmentId = segmentedMicAudio ? "microphone-audio-recording-segment-001" : null,
                        MicrophoneAudioStartOffsetMs = segmentedMicAudio ? 0 : null,
                    },
                    new RecordingSessionSpanData
                    {
                        Id = "span-002",
                        StartOffsetMs = 2500,
                        DurationMs = 2500,
                        PrimaryVideoSourceId = "screen-recording",
                        PrimaryVideoSegmentId = "screen-recording-segment-002",
                        PrimaryVideoPath = "media\\screen\\segment-002.mp4",
                        SystemAudioPath = segmentedSystemAudio ? "media\\system-audio\\segment-002.wav" : null,
                        SystemAudioSourceId = segmentedSystemAudio ? "system-audio-recording" : null,
                        SystemAudioSegmentId = segmentedSystemAudio ? "system-audio-recording-segment-002" : null,
                        SystemAudioStartOffsetMs = segmentedSystemAudio ? 0 : null,
                        MicrophoneAudioPath = segmentedMicAudio ? "media\\microphone-audio\\segment-002.wav" : null,
                        MicrophoneAudioSourceId = segmentedMicAudio ? "microphone-audio-recording" : null,
                        MicrophoneAudioSegmentId = segmentedMicAudio ? "microphone-audio-recording-segment-002" : null,
                        MicrophoneAudioStartOffsetMs = segmentedMicAudio ? 0 : null,
                    },
                ]
                : Array.Empty<RecordingSessionSpanData>(),
            Metadata = new SessionMetadata
            {
                DurationMs = 5_000,
                ClockFrequency = 10_000_000,
                SystemAudioStartOffsetTicks = 0,
                MicAudioStartOffsetTicks = 5_000,
            },
            RecordingRuntime = null,
            InitialExportSettings = null,
            RecordingRegion = null,
            RecordingCaptureIntent = null,
            TimelineEdits = TimelineEditDocument.CreateDefault(5_000),
            ManualZoom = ManualZoomDocument.CreateDefault(5_000),
            WebcamLayout = WebcamLayoutDocument.CreateDefault(5_000, 5_000),
            CursorVisibility = CursorVisibilityDocument.CreateDefault(5_000, 5_000),
            SegmentVolume = segmentVolume ?? SegmentVolumeDocument.CreateDefault(5_000, 5_000),
            CursorEvents = Array.Empty<ScreenStudio.Core.PostProcessing.CursorPoint>(),
            ClickEvents = clickEvents ?? Array.Empty<ScreenStudio.Core.PostProcessing.ClickEventData>(),
            KeyboardEvents = Array.Empty<KeyboardEventData>(),
        };

    private static CompiledTimeline CreateTimeline()
        => TimelineValidator.Compile(TimelineEditDocument.CreateDefault(5_000));

    private static string CreateTempAudioFile()
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.wav");
        File.WriteAllBytes(path, [0x52, 0x49, 0x46, 0x46]);
        return path;
    }
}
