using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public sealed class RecordingRuntimeDocumentTests
{
    [Fact]
    public void SaveAndLoad_RoundTripsSingleSpanRuntime()
    {
        using var temp = new TemporaryDirectory();

        var document = new RecordingRuntimeDocument
        {
            FinalizeState = RecordingRuntimeDocument.FinalizedFinalizeState,
            Spans =
            [
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = 4_500,
                    PrimaryVideoSourceId = "screen-recording",
                    WebcamVideoSourceId = "webcam-recording",
                    SystemAudioSourceId = "system-audio-recording",
                    MicrophoneAudioSourceId = "microphone-audio-recording",
                },
            ],
        };

        document.Save(temp.Path);
        RecordingRuntimeDocument loaded = RecordingRuntimeDocument.Load(RecordingRuntimeDocument.GetPath(temp.Path));

        Assert.Equal(RecordingRuntimeDocument.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal(RecordingRuntimeDocument.CurrentRuntimeGeneration, loaded.RuntimeGeneration);
        Assert.Equal(RecordingRuntimeDocument.SingleSpanTimelineModel, loaded.TimelineModel);
        Assert.Equal(RecordingRuntimeDocument.DisplayCaptureMode, loaded.CaptureMode);
        Assert.Equal(RecordingRuntimeDocument.FinalizedFinalizeState, loaded.FinalizeState);
        RecordingRuntimeSpanDocument span = Assert.Single(loaded.Spans);
        Assert.Equal("span-001", span.Id);
        Assert.Equal(4_500, span.DurationMs);
        Assert.Equal("screen-recording", span.PrimaryVideoSourceId);
        Assert.Equal("webcam-recording", span.WebcamVideoSourceId);
        Assert.Equal("system-audio-recording", span.SystemAudioSourceId);
        Assert.Equal("microphone-audio-recording", span.MicrophoneAudioSourceId);
    }

    [Fact]
    public void SaveAndLoad_PreservesTrueRegionCaptureRuntime()
    {
        using var temp = new TemporaryDirectory();

        var document = new RecordingRuntimeDocument
        {
            CaptureMode = RecordingRuntimeDocument.RegionCaptureMode,
            RequestedCaptureMode = RecordingRuntimeDocument.RegionCaptureMode,
            SelectedRegionAppliedToPrimaryMedia = true,
            FinalizeState = RecordingRuntimeDocument.FinalizedFinalizeState,
            Spans =
            [
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = 3_000,
                    PrimaryVideoSourceId = "screen-recording",
                },
            ],
        };

        document.Save(temp.Path);
        RecordingRuntimeDocument loaded = RecordingRuntimeDocument.Load(RecordingRuntimeDocument.GetPath(temp.Path));

        Assert.Equal(RecordingRuntimeDocument.RegionCaptureMode, loaded.CaptureMode);
        Assert.Equal(RecordingRuntimeDocument.RegionCaptureMode, loaded.RequestedCaptureMode);
        Assert.True(loaded.SelectedRegionAppliedToPrimaryMedia);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsSegmentedSpanRuntime()
    {
        using var temp = new TemporaryDirectory();

        var document = new RecordingRuntimeDocument
        {
            TimelineModel = RecordingRuntimeDocument.SegmentedSpansTimelineModel,
            FinalizeState = RecordingRuntimeDocument.FinalizedFinalizeState,
            Spans =
            [
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = 1_500,
                    PrimaryVideoSourceId = "screen-recording",
                    PrimaryVideoSegmentId = "screen-recording-segment-001",
                    SystemAudioSourceId = "system-audio-recording",
                    SystemAudioSegmentId = "system-audio-recording-segment-001",
                    SystemAudioStartOffsetMs = 25,
                },
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-002",
                    StartOffsetMs = 1_500,
                    DurationMs = 1_500,
                    PrimaryVideoSourceId = "screen-recording",
                    PrimaryVideoSegmentId = "screen-recording-segment-002",
                },
            ],
        };

        document.Save(temp.Path);
        RecordingRuntimeDocument loaded = RecordingRuntimeDocument.Load(RecordingRuntimeDocument.GetPath(temp.Path));

        Assert.Equal(RecordingRuntimeDocument.SegmentedSpansTimelineModel, loaded.TimelineModel);
        Assert.Equal(2, loaded.Spans.Count);
        Assert.Equal("screen-recording-segment-001", loaded.Spans[0].PrimaryVideoSegmentId);
        Assert.Equal(25, loaded.Spans[0].SystemAudioStartOffsetMs);
        Assert.Equal("screen-recording-segment-002", loaded.Spans[1].PrimaryVideoSegmentId);
    }

    [Fact]
    public void Save_ThrowsWhenSegmentedSpanOmitsPrimarySegmentId()
    {
        using var temp = new TemporaryDirectory();

        var document = new RecordingRuntimeDocument
        {
            TimelineModel = RecordingRuntimeDocument.SegmentedSpansTimelineModel,
            FinalizeState = RecordingRuntimeDocument.PendingFinalizeState,
            Spans =
            [
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = 1_500,
                    PrimaryVideoSourceId = "screen-recording",
                },
            ],
        };

        var ex = Assert.Throws<InvalidDataException>(() => document.Save(temp.Path));

        Assert.Contains("primaryVideoSegmentId", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Save_ThrowsWhenFinalizedSegmentedSpanHasNullDuration()
    {
        using var temp = new TemporaryDirectory();

        var document = new RecordingRuntimeDocument
        {
            TimelineModel = RecordingRuntimeDocument.SegmentedSpansTimelineModel,
            FinalizeState = RecordingRuntimeDocument.FinalizedFinalizeState,
            Spans =
            [
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = null,
                    PrimaryVideoSourceId = "screen-recording",
                    PrimaryVideoSegmentId = "screen-recording-segment-001",
                },
            ],
        };

        var ex = Assert.Throws<InvalidDataException>(() => document.Save(temp.Path));

        Assert.Contains("durationMs", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Save_ThrowsWhenSingleSpanTimelineContainsMultipleSpans()
    {
        using var temp = new TemporaryDirectory();

        var document = new RecordingRuntimeDocument
        {
            TimelineModel = RecordingRuntimeDocument.SingleSpanTimelineModel,
            FinalizeState = RecordingRuntimeDocument.FinalizedFinalizeState,
            Spans =
            [
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = 1_000,
                    PrimaryVideoSourceId = "screen-recording",
                },
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-002",
                    StartOffsetMs = 1_000,
                    DurationMs = 1_000,
                    PrimaryVideoSourceId = "screen-recording",
                },
            ],
        };

        var ex = Assert.Throws<InvalidDataException>(() => document.Save(temp.Path));

        Assert.Contains("exactly one span", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Save_ThrowsWhenPendingRuntimeHasOpenNonTerminalSpan()
    {
        using var temp = new TemporaryDirectory();

        var document = new RecordingRuntimeDocument
        {
            TimelineModel = RecordingRuntimeDocument.SegmentedSpansTimelineModel,
            FinalizeState = RecordingRuntimeDocument.PendingFinalizeState,
            Spans =
            [
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = null,
                    PrimaryVideoSourceId = "screen-recording",
                    PrimaryVideoSegmentId = "screen-recording-segment-001",
                },
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-002",
                    StartOffsetMs = 1_000,
                    DurationMs = 1_000,
                    PrimaryVideoSourceId = "screen-recording",
                    PrimaryVideoSegmentId = "screen-recording-segment-002",
                },
            ],
        };

        var ex = Assert.Throws<InvalidDataException>(() => document.Save(temp.Path));

        Assert.Contains("open before the final span", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Save_ThrowsWhenSelectedRegionAppliedWithoutRequestedRegionMode()
    {
        using var temp = new TemporaryDirectory();

        var document = new RecordingRuntimeDocument
        {
            CaptureMode = RecordingRuntimeDocument.RegionCaptureMode,
            SelectedRegionAppliedToPrimaryMedia = true,
            FinalizeState = RecordingRuntimeDocument.FinalizedFinalizeState,
            Spans =
            [
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = 1_000,
                    PrimaryVideoSourceId = "screen-recording",
                },
            ],
        };

        var ex = Assert.Throws<InvalidDataException>(() => document.Save(temp.Path));

        Assert.Contains("requestedCaptureMode", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "ScreenStudio.Core.Tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
    }
}
