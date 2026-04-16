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
