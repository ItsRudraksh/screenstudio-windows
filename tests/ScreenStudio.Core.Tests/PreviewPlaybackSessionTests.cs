using ScreenStudio.Core.Export;
using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public sealed class PreviewPlaybackSessionTests
{
    [Fact]
    public void ClampEditedMs_ClampsToTimelineBounds()
    {
        Assert.Equal(0, PreviewPlaybackSession.ClampEditedMs(-25, 10_000), 3);
        Assert.Equal(5_000, PreviewPlaybackSession.ClampEditedMs(5_000, 10_000), 3);
        Assert.Equal(10_000, PreviewPlaybackSession.ClampEditedMs(15_000, 10_000), 3);
    }

    [Fact]
    public void RequiresResetForEditedTime_ReturnsFalse_WhenNoFrameHasRendered()
    {
        Assert.False(PreviewPlaybackSession.RequiresResetForEditedTime(null, 250));
    }

    [Fact]
    public void RequiresResetForEditedTime_ReturnsFalse_ForSameOrLaterPlayhead()
    {
        Assert.False(PreviewPlaybackSession.RequiresResetForEditedTime(1_000, 1_000));
        Assert.False(PreviewPlaybackSession.RequiresResetForEditedTime(1_000, 1_250));
    }

    [Fact]
    public void RequiresResetForEditedTime_AllowsTinyFloatingPointJitter()
    {
        Assert.False(PreviewPlaybackSession.RequiresResetForEditedTime(1_000, 999.995));
    }

    [Fact]
    public void RequiresResetForEditedTime_ReturnsTrue_ForMeaningfulBackwardSeek()
    {
        Assert.True(PreviewPlaybackSession.RequiresResetForEditedTime(1_000, 900));
    }

    [Fact]
    public void EnsurePlaybackSupported_ThrowsForSegmentedPrimaryVideo()
    {
        var session = CreateSessionData(segmentedPrimaryVideo: true);

        var ex = Assert.Throws<InvalidOperationException>(() => PreviewPlaybackSession.EnsurePlaybackSupported(session));

        Assert.Contains("Segmented primary video playback preview", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EnsurePreviewStillSupported_ThrowsForSegmentedPrimaryVideo()
    {
        var session = CreateSessionData(segmentedPrimaryVideo: true);

        var ex = Assert.Throws<InvalidOperationException>(() => PreviewFrameRenderer.EnsurePreviewSupported(session));

        Assert.Contains("Segmented primary video preview", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static RecordingSessionData CreateSessionData(bool segmentedPrimaryVideo)
        => new()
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
                    SupportsContinuousPrimaryVideo = !segmentedPrimaryVideo,
                    SupportsSegmentedPrimaryVideo = segmentedPrimaryVideo,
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
                            ]
                            : [
                                new ResolvedSessionMediaSegment
                                {
                                    Id = "screen-recording-segment-001",
                                    RelativePath = "screen.mp4",
                                    FullPath = "screen.mp4",
                                    Exists = true,
                                    StartMs = 0,
                                    DurationMs = 2000,
                                },
                            ],
                    },
                ],
            },
            Capabilities = new ResolvedSessionCapabilities
            {
                SupportsContinuousPrimaryVideo = !segmentedPrimaryVideo,
                SupportsSegmentedPrimaryVideo = segmentedPrimaryVideo,
            },
            RecordingRuntime = null,
            Spans = segmentedPrimaryVideo
                ? [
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
                ]
                : Array.Empty<RecordingSessionSpanData>(),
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
}
