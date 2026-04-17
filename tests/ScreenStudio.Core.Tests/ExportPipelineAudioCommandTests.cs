using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public sealed class ExportPipelineAudioCommandTests
{
    [Fact]
    public void BuildMuxArguments_LoopingTrack_AddsStreamLoopBeforeInput()
    {
        var plan = new AudioExportPlan(
            [
                new AudioExportInput(
                    @"C:\music.wav",
                    0,
                    1.0,
                    "bgm",
                    AudioExportInputRole.BackgroundMusic,
                    AudioInputTimingMode.EditedTimelineLooping,
                    LoopEnabled: true),
            ],
            "[1:a]atrim=start=0:end=5,asetpts=PTS-STARTPTS[bgm_out];[bgm_out]volume=1[bgm_gain]",
            "bgm_gain",
            true);

        string args = ExportPipeline.BuildMuxArguments(@"C:\video.mp4", @"C:\out.mp4", plan);

        Assert.Contains("-stream_loop -1 -i \"C:\\music.wav\"", args);
        Assert.Contains("-map 0:v -map \"[bgm_gain]\"", args);
    }

    [Fact]
    public void BuildMuxArguments_NoAudio_UsesVideoCopyOnly()
    {
        var plan = new AudioExportPlan(Array.Empty<AudioExportInput>(), string.Empty, string.Empty, false);

        string args = ExportPipeline.BuildMuxArguments(@"C:\video.mp4", @"C:\out.mp4", plan);

        Assert.Equal("-y -i \"C:\\video.mp4\" -c:v copy \"C:\\out.mp4\"", args);
    }

    [Fact]
    public void EnsureExportSupported_ThrowsForSegmentedPrimaryVideo()
    {
        var session = new RecordingSessionData
        {
            SessionDir = "session",
            ScreenVideoPath = "screen.mp4",
            SystemAudioPath = null,
            MicAudioPath = null,
            WebcamVideoPath = null,
            Media = new ResolvedSessionMedia
            {
                SessionDir = "session",
                Capabilities = new ResolvedSessionCapabilities
                {
                    SupportsSegmentedPrimaryVideo = true,
                },
                Sources =
                [
                    new ResolvedSessionMediaSource
                    {
                        Id = "screen-recording",
                        Role = SessionMediaSourceResolver.ScreenRole,
                        Origin = SessionMediaSourceResolver.RecordedOrigin,
                        Segments =
                        [
                            new ResolvedSessionMediaSegment
                            {
                                Id = "screen-recording-segment-001",
                                RelativePath = "media\\screen\\segment-001.mp4",
                                FullPath = "media\\screen\\segment-001.mp4",
                                Exists = true,
                                StartMs = 0,
                                DurationMs = 1000,
                            },
                            new ResolvedSessionMediaSegment
                            {
                                Id = "screen-recording-segment-002",
                                RelativePath = "media\\screen\\segment-002.mp4",
                                FullPath = "media\\screen\\segment-002.mp4",
                                Exists = true,
                                StartMs = 1000,
                                DurationMs = 1000,
                            },
                        ],
                    },
                ],
            },
            Capabilities = new ResolvedSessionCapabilities
            {
                SupportsSegmentedPrimaryVideo = true,
            },
            RecordingRuntime = null,
            Spans =
            [
                new RecordingSessionSpanData
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = 1000,
                    PrimaryVideoSourceId = "screen-recording",
                    PrimaryVideoSegmentId = "screen-recording-segment-001",
                    PrimaryVideoPath = "media\\screen\\segment-001.mp4",
                },
                new RecordingSessionSpanData
                {
                    Id = "span-002",
                    StartOffsetMs = 1000,
                    DurationMs = 1000,
                    PrimaryVideoSourceId = "screen-recording",
                    PrimaryVideoSegmentId = "screen-recording-segment-002",
                    PrimaryVideoPath = "media\\screen\\segment-002.mp4",
                },
            ],
            Metadata = new SessionMetadata
            {
                Width = 1920,
                Height = 1080,
                TargetFps = 60,
                DurationMs = 2000,
                TotalFrames = 120,
            },
            InitialExportSettings = null,
            RecordingRegion = null,
            RecordingCaptureIntent = null,
            TimelineEdits = TimelineEditDocument.CreateDefault(2000),
            ManualZoom = ManualZoomDocument.CreateDefault(2000),
            WebcamLayout = WebcamLayoutDocument.CreateDefault(2000, 2000),
            CursorVisibility = CursorVisibilityDocument.CreateDefault(2000, 2000),
            SegmentVolume = SegmentVolumeDocument.CreateDefault(2000, 2000),
            CursorEvents = Array.Empty<ScreenStudio.Core.PostProcessing.CursorPoint>(),
            ClickEvents = Array.Empty<ScreenStudio.Core.PostProcessing.ClickEventData>(),
            KeyboardEvents = Array.Empty<KeyboardEventData>(),
        };

        var ex = Assert.Throws<InvalidOperationException>(() => ExportPipeline.EnsureExportSupported(session));

        Assert.Contains("Segmented primary video export", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}
