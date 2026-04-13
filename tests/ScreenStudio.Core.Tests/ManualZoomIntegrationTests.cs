using System.Text.Json;
using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.PostProcessing;
using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public sealed class ManualZoomIntegrationTests
{
    [Fact]
    public void SaveAndLoad_RoundTripsEmptyManualZoomDocument()
    {
        using var temp = new TemporarySessionDirectory();
        var document = ManualZoomDocument.CreateDefault(12_500);

        document.Save(temp.Path);
        var loaded = ManualZoomDocument.Load(ManualZoomDocument.GetPath(temp.Path));

        Assert.Equal(ManualZoomDocument.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal(12_500, loaded.SourceDurationMs, 3);
        Assert.Equal(12_500, loaded.EditedDurationMs, 3);
        Assert.Empty(loaded.Regions);
    }

    [Fact]
    public void Load_RejectsOverlappingEnabledRegions()
    {
        using var temp = new TemporarySessionDirectory();
        File.WriteAllText(
            ManualZoomDocument.GetPath(temp.Path),
            """
            {
              "schemaVersion": 1,
              "sourceDurationMs": 8000,
              "regions": [
                {
                  "id": "first",
                  "enabled": true,
                  "editedStartMs": 1000,
                  "editedEndMs": 2000,
                  "left": 0.1,
                  "top": 0.1,
                  "width": 0.2,
                  "height": 0.2
                },
                {
                  "id": "second",
                  "enabled": true,
                  "editedStartMs": 1500,
                  "editedEndMs": 2500,
                  "left": 0.5,
                  "top": 0.5,
                  "width": 0.2,
                  "height": 0.2
                }
              ]
            }
            """);

        var ex = Assert.Throws<InvalidDataException>(
            () => ManualZoomDocument.Load(ManualZoomDocument.GetPath(temp.Path)));

        Assert.Contains("overlap", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SessionLoader_LoadsDefaultManualZoomDocument_WhenFileIsMissing()
    {
        using var temp = new TemporarySessionDirectory();
        WriteMinimalSession(temp.Path, durationMs: 9_000);

        var loaded = SessionLoader.Load(temp.Path);

        Assert.NotNull(loaded.ManualZoom);
        Assert.Equal(ManualZoomDocument.CurrentSchemaVersion, loaded.ManualZoom.SchemaVersion);
        Assert.Equal(9_000, loaded.ManualZoom.SourceDurationMs, 3);
        Assert.Equal(9_000, loaded.ManualZoom.EditedDurationMs, 3);
        Assert.Empty(loaded.ManualZoom.Regions);
    }

    [Fact]
    public void SessionLoader_LoadsManualZoomDefaultWithEditedTimelineDuration_WhenTimelineIsSlowed()
    {
        using var temp = new TemporarySessionDirectory();
        WriteMinimalSession(temp.Path, durationMs: 10_000);

        var timeline = new TimelineEditDocument
        {
            SourceDurationMs = 10_000,
            Segments =
            [
                new TimelineSegment { SourceStartMs = 0, SourceEndMs = 4_000, SpeedFactor = 1.0 },
                new TimelineSegment { SourceStartMs = 4_000, SourceEndMs = 10_000, SpeedFactor = 0.5 },
            ],
        };
        timeline.Save(temp.Path);

        var loaded = SessionLoader.Load(temp.Path);

        Assert.Equal(10_000, loaded.ManualZoom.SourceDurationMs, 3);
        Assert.Equal(16_000, loaded.ManualZoom.EditedDurationMs, 3);
    }

    [Fact]
    public void SessionLoader_LoadsWebcamLayoutDefaultWithEditedTimelineDuration_WhenTimelineIsSlowed()
    {
        using var temp = new TemporarySessionDirectory();
        WriteMinimalSession(temp.Path, durationMs: 10_000);

        var timeline = new TimelineEditDocument
        {
            SourceDurationMs = 10_000,
            Segments =
            [
                new TimelineSegment { SourceStartMs = 0, SourceEndMs = 4_000, SpeedFactor = 1.0 },
                new TimelineSegment { SourceStartMs = 4_000, SourceEndMs = 10_000, SpeedFactor = 0.5 },
            ],
        };
        timeline.Save(temp.Path);

        var loaded = SessionLoader.Load(temp.Path);

        Assert.Equal(10_000, loaded.WebcamLayout.SourceDurationMs, 3);
        Assert.Equal(16_000, loaded.WebcamLayout.EditedDurationMs, 3);
        Assert.Empty(loaded.WebcamLayout.Events);
    }

    [Fact]
    public void SessionLoader_LoadsCursorVisibilityDefaultWithEditedTimelineDuration_WhenTimelineIsSlowed()
    {
        using var temp = new TemporarySessionDirectory();
        WriteMinimalSession(temp.Path, durationMs: 10_000);

        var timeline = new TimelineEditDocument
        {
            SourceDurationMs = 10_000,
            Segments =
            [
                new TimelineSegment { SourceStartMs = 0, SourceEndMs = 4_000, SpeedFactor = 1.0 },
                new TimelineSegment { SourceStartMs = 4_000, SourceEndMs = 10_000, SpeedFactor = 0.5 },
            ],
        };
        timeline.Save(temp.Path);

        var loaded = SessionLoader.Load(temp.Path);

        Assert.Equal(10_000, loaded.CursorVisibility.SourceDurationMs, 3);
        Assert.Equal(16_000, loaded.CursorVisibility.EditedDurationMs, 3);
        Assert.Empty(loaded.CursorVisibility.Ranges);
    }

    [Fact]
    public void CursorVisibilityRebase_DropsOutOfRangeRanges_AndRemainsValid()
    {
        var document = new CursorVisibilityDocument
        {
            SourceDurationMs = 12_000,
            EditedDurationMs = 12_000,
            Ranges =
            [
                new CursorVisibilityRange
                {
                    Id = "keep",
                    EditedStartMs = 3_000,
                    EditedEndMs = 4_500,
                    Enabled = true,
                },
                new CursorVisibilityRange
                {
                    Id = "drop",
                    EditedStartMs = 10_000,
                    EditedEndMs = 12_000,
                    Enabled = true,
                },
            ],
        };

        CursorVisibilityDocument rebased = CursorVisibilityEditOperations.RebaseEditedDuration(document, 5_000);
        CursorVisibilityDocument normalized = CursorVisibilityValidator.Normalize(rebased);

        Assert.Single(normalized.Ranges);
        Assert.Equal("keep", normalized.Ranges[0].Id);
        Assert.Equal(3_000, normalized.Ranges[0].EditedStartMs, 3);
        Assert.Equal(4_500, normalized.Ranges[0].EditedEndMs, 3);
        Assert.Equal(5_000, normalized.EditedDurationMs, 3);
    }

    [Fact]
    public void WebcamLayoutRebase_DropsOutOfRangeEvents_AndRemainsValid()
    {
        var document = new WebcamLayoutDocument
        {
            SourceDurationMs = 12_000,
            EditedDurationMs = 12_000,
            Events =
            [
                new WebcamLayoutEvent
                {
                    Id = "fullscreen",
                    EditedStartMs = 3_000,
                    EditedEndMs = 4_500,
                    Mode = WebcamLayoutMode.FullScreen,
                    Enabled = true,
                },
                new WebcamLayoutEvent
                {
                    Id = "pip",
                    EditedStartMs = 10_000,
                    EditedEndMs = 12_000,
                    Mode = WebcamLayoutMode.PictureInPicture,
                    Enabled = true,
                },
            ],
        };

        WebcamLayoutDocument rebased = WebcamLayoutEditOperations.RebaseEditedDuration(document, 5_000);
        WebcamLayoutDocument normalized = WebcamLayoutValidator.Normalize(rebased);

        Assert.Single(normalized.Events);
        Assert.Equal("fullscreen", normalized.Events[0].Id);
        Assert.Equal(3_000, normalized.Events[0].EditedStartMs, 3);
        Assert.Equal(4_500, normalized.Events[0].EditedEndMs, 3);
        Assert.Equal(5_000, normalized.EditedDurationMs, 3);
    }

    [Fact]
    public void ManualRegion_UsesEditedTimelineTime_AndCompilesNormalizedRectToFocusCenter()
    {
        var settings = CreateSettings();
        var manualZoom = new ManualZoomDocument
        {
            SourceDurationMs = 10_000,
            Regions =
            [
                new ManualZoomRegion
                {
                    Id = "manual",
                    EditedStartMs = 1_000,
                    EditedEndMs = 2_000,
                    Left = 0.10f,
                    Top = 0.20f,
                    Width = 0.40f,
                    Height = 0.20f,
                    ZoomLevelOverride = 2.25f,
                }
            ],
        };

        var generator = new ZoomKeyframeGenerator(
            [],
            manualZoom,
            settings,
            new CursorSmoother([], settings.CursorSmoothingTension),
            timelineMapper: null,
            sourceWidth: 1000,
            sourceHeight: 800);

        var zoom = generator.GetZoomState(1_500);

        Assert.Equal(300, zoom.FocusX, 3);
        Assert.Equal(240, zoom.FocusY, 3);
        Assert.Equal(2.25f, zoom.Scale, 3);
    }

    [Fact]
    public void AutoClickWindows_MapSourceClicksIntoEditedTimelineTime()
    {
        var settings = CreateSettings();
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

        var beforeMappedWindow = generator.GetZoomState(2_500);
        var duringMappedWindow = generator.GetZoomState(3_000);
        var afterMappedWindow = generator.GetZoomState(4_300);

        Assert.Equal(1f, beforeMappedWindow.Scale, 3);
        Assert.True(duringMappedWindow.Scale > 1f);
        Assert.Equal(800, duringMappedWindow.FocusX, 3);
        Assert.Equal(200, duringMappedWindow.FocusY, 3);
        Assert.Equal(1f, afterMappedWindow.Scale, 3);
    }

    [Fact]
    public void ManualRegion_OverridesAutoZoomOnlyDuringOverlap()
    {
        var settings = CreateSettings();
        var manualZoom = new ManualZoomDocument
        {
            SourceDurationMs = 8_000,
            Regions =
            [
                new ManualZoomRegion
                {
                    Id = "manual",
                    EditedStartMs = 1_200,
                    EditedEndMs = 1_600,
                    Left = 0.10f,
                    Top = 0.10f,
                    Width = 0.20f,
                    Height = 0.20f,
                }
            ],
        };
        var generator = new ZoomKeyframeGenerator(
            [new ClickEventData(800, 800, "left", true, 1_000)],
            manualZoom,
            settings,
            new CursorSmoother([], settings.CursorSmoothingTension),
            timelineMapper: null,
            sourceWidth: 1000,
            sourceHeight: 1000);

        var beforeManual = generator.GetZoomState(1_100);
        var duringManual = generator.GetZoomState(1_400);
        var afterManual = generator.GetZoomState(1_900);

        Assert.True(beforeManual.Scale > 1f);
        Assert.Equal(800, beforeManual.FocusX, 3);
        Assert.Equal(800, beforeManual.FocusY, 3);

        Assert.True(duringManual.Scale > 1f);
        Assert.Equal(200, duringManual.FocusX, 3);
        Assert.Equal(200, duringManual.FocusY, 3);

        Assert.True(afterManual.Scale > 1f);
        Assert.Equal(800, afterManual.FocusX, 3);
        Assert.Equal(800, afterManual.FocusY, 3);
    }

    [Fact]
    public void EmptyManualDocument_PreservesClickOnlyZoomBehavior()
    {
        var settings = CreateSettings();
        var smoother = new CursorSmoother([], settings.CursorSmoothingTension);
        var clicks = new[] { new ClickEventData(640, 360, "left", true, 1_000) };
        var withoutManual = new ZoomKeyframeGenerator(clicks, settings, smoother, 1280, 720);
        var withEmptyManual = new ZoomKeyframeGenerator(
            clicks,
            ManualZoomDocument.CreateDefault(5_000),
            settings,
            smoother,
            timelineMapper: null,
            sourceWidth: 1280,
            sourceHeight: 720);

        double[] sampleTimesMs = [700, 1_000, 1_400, 2_100, 2_500];
        foreach (double sampleTimeMs in sampleTimesMs)
        {
            var expected = withoutManual.GetZoomState(sampleTimeMs);
            var actual = withEmptyManual.GetZoomState(sampleTimeMs);

            Assert.Equal(expected.FocusX, actual.FocusX, 3);
            Assert.Equal(expected.FocusY, actual.FocusY, 3);
            Assert.Equal(expected.Scale, actual.Scale, 3);
        }
    }

    [Fact]
    public void ManualRegion_InstantStyle_JumpsImmediatelyAndSnapsBack()
    {
        var settings = CreateSettings();
        settings.ZoomAnimationStyle = ZoomAnimationStyle.Instant;

        var manualZoom = new ManualZoomDocument
        {
            SourceDurationMs = 5_000,
            Regions =
            [
                new ManualZoomRegion
                {
                    Id = "instant",
                    EditedStartMs = 1_000,
                    EditedEndMs = 2_000,
                    Left = 0.20f,
                    Top = 0.20f,
                    Width = 0.20f,
                    Height = 0.20f,
                }
            ],
        };

        var generator = new ZoomKeyframeGenerator(
            [],
            manualZoom,
            settings,
            new CursorSmoother([], settings.CursorSmoothingTension),
            timelineMapper: null,
            sourceWidth: 1000,
            sourceHeight: 1000);

        Assert.Equal(1f, generator.GetZoomState(999).Scale, 3);
        Assert.Equal(settings.ZoomLevel, generator.GetZoomState(1_000).Scale, 3);
        Assert.Equal(settings.ZoomLevel, generator.GetZoomState(1_500).Scale, 3);
        Assert.Equal(1f, generator.GetZoomState(2_001).Scale, 3);
    }

    [Fact]
    public void AutoClickWindows_SpeedPresetChangesRampTiming()
    {
        var fast = CreateSettings();
        fast.ZoomAnimationSpeedPreset = ZoomAnimationSpeedPreset.Fast;

        var slow = CreateSettings();
        slow.ZoomAnimationSpeedPreset = ZoomAnimationSpeedPreset.Slow;

        var click = new[] { new ClickEventData(640, 360, "left", true, 1_000) };
        var fastGenerator = new ZoomKeyframeGenerator(click, fast, new CursorSmoother([], fast.CursorSmoothingTension), 1280, 720);
        var slowGenerator = new ZoomKeyframeGenerator(click, slow, new CursorSmoother([], slow.CursorSmoothingTension), 1280, 720);

        float fastScale = fastGenerator.GetZoomState(900).Scale;
        float slowScale = slowGenerator.GetZoomState(900).Scale;

        Assert.True(slowScale > fastScale);
        Assert.Equal(640, fastGenerator.GetZoomState(1_000).FocusX, 3);
        Assert.Equal(360, slowGenerator.GetZoomState(1_000).FocusY, 3);
    }

    private static ExportSettings CreateSettings() => new()
    {
        ZoomEnabled = true,
        ZoomLevel = 1.8f,
        ZoomHoldDurationMs = 800,
        ZoomTransitionDurationMs = 400,
    };

    private static void WriteMinimalSession(string sessionDir, double durationMs)
    {
        File.WriteAllText(Path.Combine(sessionDir, "screen.mp4"), "stub");

        var metadata = new SessionMetadata
        {
            Width = 1920,
            Height = 1080,
            TargetFps = 60,
            TotalFrames = 540,
            DroppedFrames = 0,
            DurationMs = durationMs,
            StartTimeUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            SystemAudioStartOffsetTicks = 0,
            MicAudioStartOffsetTicks = 0,
            ClockFrequency = 10_000_000,
            SystemAudioCaptured = false,
            MicAudioCaptured = false,
            KeyboardEventsCaptured = false,
            WebcamCaptured = false,
            WebcamWidth = 0,
            WebcamHeight = 0,
            WebcamFps = 0,
            WebcamStartOffsetTicks = 0,
        };

        var json = JsonSerializer.Serialize(
            metadata,
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                WriteIndented = true,
            });
        File.WriteAllText(Path.Combine(sessionDir, "session_metadata.json"), json);
    }

    private sealed class TemporarySessionDirectory : IDisposable
    {
        public TemporarySessionDirectory()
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
