using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public sealed class RecordingSessionPersistenceTests
{
    [Fact]
    public void BuildPersistenceArtifacts_CreatesIncrementalSingleSpanManifests()
    {
        var artifacts = RecordingSession.BuildPersistenceArtifacts(
            spans:
            [
                new RecordingSession.RecordingSpanPersistenceState
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = null,
                    ScreenSegmentId = "screen-recording-segment-001",
                    ScreenRelativePath = SessionStoragePaths.ScreenVideoFileName,
                    WebcamSegmentId = "webcam-recording-segment-001",
                    WebcamRelativePath = SessionStoragePaths.WebcamVideoFileName,
                    SystemAudioSegmentId = "system-audio-recording-segment-001",
                    SystemAudioRelativePath = SessionStoragePaths.SystemAudioFileName,
                    MicAudioSegmentId = "microphone-audio-recording-segment-001",
                    MicAudioRelativePath = SessionStoragePaths.MicAudioFileName,
                },
            ],
            finalizeState: RecordingRuntimeDocument.PendingFinalizeState,
            durationMs: null,
            recordingCaptureIntent: null,
            selectedRegionAppliedToPrimaryMedia: false);

        Assert.Equal(RecordingRuntimeDocument.SingleSpanTimelineModel, artifacts.Runtime.TimelineModel);
        Assert.Equal(RecordingRuntimeDocument.PendingFinalizeState, artifacts.Runtime.FinalizeState);

        var screenSource = Assert.Single(
            artifacts.MediaSources.Sources,
            source => string.Equals(source.Role, SessionMediaSourceResolver.ScreenRole, StringComparison.OrdinalIgnoreCase));
        var screenSegment = Assert.Single(screenSource.Segments);
        Assert.Equal(SessionStoragePaths.ScreenVideoFileName, screenSegment.RelativePath);
        Assert.Null(screenSegment.DurationMs);

        Assert.True(artifacts.Capabilities.Media.HasRecordedMedia);
        Assert.False(artifacts.Capabilities.Media.HasSegmentedMedia);

        var runtimeSpan = Assert.Single(artifacts.Runtime.Spans);
        Assert.Equal("screen-recording-segment-001", runtimeSpan.PrimaryVideoSegmentId);
        Assert.Equal("webcam-recording-segment-001", runtimeSpan.WebcamVideoSegmentId);
        Assert.Equal("system-audio-recording-segment-001", runtimeSpan.SystemAudioSegmentId);
        Assert.Equal("microphone-audio-recording-segment-001", runtimeSpan.MicrophoneAudioSegmentId);
    }

    [Fact]
    public void BuildPersistenceArtifacts_CreatesSegmentedRuntimeWhenMultipleSpansExist()
    {
        var artifacts = RecordingSession.BuildPersistenceArtifacts(
            spans:
            [
                new RecordingSession.RecordingSpanPersistenceState
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = 1_500,
                    ScreenSegmentId = "screen-recording-segment-001",
                    ScreenRelativePath = SessionStoragePaths.ScreenVideoFileName,
                },
                new RecordingSession.RecordingSpanPersistenceState
                {
                    Id = "span-002",
                    StartOffsetMs = 1_500,
                    DurationMs = 1_750,
                    ScreenSegmentId = "screen-recording-segment-002",
                    ScreenRelativePath = SessionStoragePaths.GetRecordedSegmentRelativePath(
                        SessionMediaSourceResolver.ScreenRole,
                        "screen-recording-segment-002",
                        ".mp4"),
                    WebcamSegmentId = "webcam-recording-segment-002",
                    WebcamRelativePath = SessionStoragePaths.GetRecordedSegmentRelativePath(
                        SessionMediaSourceResolver.WebcamRole,
                        "webcam-recording-segment-002",
                        ".mp4"),
                },
            ],
            finalizeState: RecordingRuntimeDocument.FinalizedFinalizeState,
            durationMs: 3_250,
            recordingCaptureIntent: null,
            selectedRegionAppliedToPrimaryMedia: false);

        Assert.Equal(RecordingRuntimeDocument.SegmentedSpansTimelineModel, artifacts.Runtime.TimelineModel);
        Assert.Equal(2, artifacts.Runtime.Spans.Count);
        Assert.True(artifacts.Capabilities.Media.HasSegmentedMedia);

        var screenSource = Assert.Single(
            artifacts.MediaSources.Sources,
            source => string.Equals(source.Role, SessionMediaSourceResolver.ScreenRole, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, screenSource.Segments.Count);
        Assert.Equal(SessionStoragePaths.ScreenVideoFileName, screenSource.Segments[0].RelativePath);
        Assert.Equal(
            SessionStoragePaths.GetRecordedSegmentRelativePath(
                SessionMediaSourceResolver.ScreenRole,
                "screen-recording-segment-002",
                ".mp4"),
            screenSource.Segments[1].RelativePath);

        Assert.Equal("screen-recording-segment-001", artifacts.Runtime.Spans[0].PrimaryVideoSegmentId);
        Assert.Equal("screen-recording-segment-002", artifacts.Runtime.Spans[1].PrimaryVideoSegmentId);
        Assert.Equal("webcam-recording-segment-002", artifacts.Runtime.Spans[1].WebcamVideoSegmentId);
    }

    [Fact]
    public void BuildPersistenceArtifacts_PreservesSegmentedAudioAndOmitsFailedSources()
    {
        string segmentedSystemAudioPath = SessionStoragePaths.GetRecordedSegmentRelativePath(
            SessionMediaSourceResolver.SystemAudioRole,
            "system-audio-recording-segment-002",
            ".wav");
        string segmentedMicAudioPath = SessionStoragePaths.GetRecordedSegmentRelativePath(
            SessionMediaSourceResolver.MicrophoneAudioRole,
            "microphone-audio-recording-segment-002",
            ".wav");

        var artifacts = RecordingSession.BuildPersistenceArtifacts(
            spans:
            [
                new RecordingSession.RecordingSpanPersistenceState
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = 1_500,
                    ScreenSegmentId = "screen-recording-segment-001",
                    ScreenRelativePath = SessionStoragePaths.ScreenVideoFileName,
                    SystemAudioSegmentId = "system-audio-recording-segment-001",
                    SystemAudioRelativePath = SessionStoragePaths.SystemAudioFileName,
                    MicAudioSegmentId = "microphone-audio-recording-segment-001",
                    MicAudioRelativePath = SessionStoragePaths.MicAudioFileName,
                },
                new RecordingSession.RecordingSpanPersistenceState
                {
                    Id = "span-002",
                    StartOffsetMs = 1_500,
                    DurationMs = 1_750,
                    ScreenSegmentId = "screen-recording-segment-002",
                    ScreenRelativePath = SessionStoragePaths.GetRecordedSegmentRelativePath(
                        SessionMediaSourceResolver.ScreenRole,
                        "screen-recording-segment-002",
                        ".mp4"),
                    SystemAudioSegmentId = "system-audio-recording-segment-002",
                    SystemAudioRelativePath = segmentedSystemAudioPath,
                    MicAudioSegmentId = null,
                    MicAudioRelativePath = null,
                },
                new RecordingSession.RecordingSpanPersistenceState
                {
                    Id = "span-003",
                    StartOffsetMs = 3_250,
                    DurationMs = 900,
                    ScreenSegmentId = "screen-recording-segment-003",
                    ScreenRelativePath = SessionStoragePaths.GetRecordedSegmentRelativePath(
                        SessionMediaSourceResolver.ScreenRole,
                        "screen-recording-segment-003",
                        ".mp4"),
                    SystemAudioSegmentId = null,
                    SystemAudioRelativePath = null,
                    MicAudioSegmentId = "microphone-audio-recording-segment-003",
                    MicAudioRelativePath = segmentedMicAudioPath,
                },
            ],
            finalizeState: RecordingRuntimeDocument.FinalizedFinalizeState,
            durationMs: 4_150,
            recordingCaptureIntent: null,
            selectedRegionAppliedToPrimaryMedia: false);

        var systemAudioSource = Assert.Single(
            artifacts.MediaSources.Sources,
            source => string.Equals(source.Role, SessionMediaSourceResolver.SystemAudioRole, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, systemAudioSource.Segments.Count);
        Assert.Equal(SessionStoragePaths.SystemAudioFileName, systemAudioSource.Segments[0].RelativePath);
        Assert.Equal(segmentedSystemAudioPath, systemAudioSource.Segments[1].RelativePath);

        var micAudioSource = Assert.Single(
            artifacts.MediaSources.Sources,
            source => string.Equals(source.Role, SessionMediaSourceResolver.MicrophoneAudioRole, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, micAudioSource.Segments.Count);
        Assert.Equal(SessionStoragePaths.MicAudioFileName, micAudioSource.Segments[0].RelativePath);
        Assert.Equal(segmentedMicAudioPath, micAudioSource.Segments[1].RelativePath);

        Assert.Equal("microphone-audio-recording-segment-001", artifacts.Runtime.Spans[0].MicrophoneAudioSegmentId);
        Assert.Equal(0, artifacts.Runtime.Spans[0].MicrophoneAudioStartOffsetMs);
        Assert.Null(artifacts.Runtime.Spans[1].MicrophoneAudioSegmentId);
        Assert.Null(artifacts.Runtime.Spans[1].MicrophoneAudioSourceId);
        Assert.Null(artifacts.Runtime.Spans[1].MicrophoneAudioStartOffsetMs);
        Assert.Null(artifacts.Runtime.Spans[2].SystemAudioSegmentId);
        Assert.Null(artifacts.Runtime.Spans[2].SystemAudioSourceId);
        Assert.Null(artifacts.Runtime.Spans[2].SystemAudioStartOffsetMs);
        Assert.Equal("microphone-audio-recording-segment-003", artifacts.Runtime.Spans[2].MicrophoneAudioSegmentId);
        Assert.Equal(0, artifacts.Runtime.Spans[2].MicrophoneAudioStartOffsetMs);
    }
}
