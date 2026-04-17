using System.Text.Json;
using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public sealed class SessionLoaderTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    [Fact]
    public void Load_UsesInitialExportSettings_WhenSessionSnapshotExists()
    {
        using var temp = new TemporarySessionDirectory();
        WriteSessionSkeleton(temp.Path);
        new SessionProjectSettingsDocument
        {
            InitialExportSettings = new ExportSettings
            {
                PlatformExportPreset = PlatformExportPreset.Shorts,
                OutputLayoutPreset = OutputLayoutPreset.Vertical9x16,
                OutputWidth = 1080,
                OutputHeight = 1920,
                OutputFps = 30,
                OutputBitrateMbps = 14,
                OutputFormat = ExportFormat.Mp4,
            },
        }.Save(temp.Path);

        var loaded = SessionLoader.Load(temp.Path);

        Assert.NotNull(loaded.InitialExportSettings);
        Assert.Equal(PlatformExportPreset.Shorts, loaded.InitialExportSettings!.PlatformExportPreset);
        Assert.Equal(OutputLayoutPreset.Vertical9x16, loaded.InitialExportSettings.OutputLayoutPreset);
        Assert.Equal(1080, loaded.InitialExportSettings.OutputWidth);
        Assert.Equal(1920, loaded.InitialExportSettings.OutputHeight);
    }

    [Fact]
    public void Load_UsesRecordingRegion_WhenSessionSnapshotExists()
    {
        using var temp = new TemporarySessionDirectory();
        WriteSessionSkeleton(temp.Path);
        new SessionProjectSettingsDocument
        {
            InitialExportSettings = new ExportSettings(),
            RecordingRegion = new RecordingRegionContract
            {
                SourceDisplayName = "Display 2",
                SourceWidth = 1920,
                SourceHeight = 1080,
                Left = 160,
                Top = 90,
                Width = 960,
                Height = 540,
            },
        }.Save(temp.Path);

        var loaded = SessionLoader.Load(temp.Path);

        Assert.NotNull(loaded.RecordingRegion);
        Assert.Equal("Display 2", loaded.RecordingRegion!.SourceDisplayName);
        Assert.Equal(160, loaded.RecordingRegion.Left);
        Assert.Equal(90, loaded.RecordingRegion.Top);
        Assert.Equal(960, loaded.RecordingRegion.Width);
        Assert.Equal(540, loaded.RecordingRegion.Height);
    }

    [Fact]
    public void Load_FallsBackWhenInitialExportSettingsAreMissing()
    {
        using var temp = new TemporarySessionDirectory();
        WriteSessionSkeleton(temp.Path);

        var loaded = SessionLoader.Load(temp.Path);

        Assert.Null(loaded.InitialExportSettings);
        Assert.Null(loaded.RecordingRegion);
    }

    [Fact]
    public void Load_FallsBackWhenInitialExportSettingsAreCorrupt()
    {
        using var temp = new TemporarySessionDirectory();
        WriteSessionSkeleton(temp.Path);
        File.WriteAllText(SessionProjectSettingsDocument.GetPath(temp.Path), "{ broken json");

        var loaded = SessionLoader.Load(temp.Path);

        Assert.Null(loaded.InitialExportSettings);
        Assert.Null(loaded.RecordingRegion);
    }

    [Fact]
    public void Load_DefaultsKeyboardTypingTelemetryCaptured_ToFalseForOlderSessions()
    {
        using var temp = new TemporarySessionDirectory();
        File.WriteAllBytes(Path.Combine(temp.Path, "screen.mp4"), Array.Empty<byte>());
        File.WriteAllText(
            Path.Combine(temp.Path, "session_metadata.json"),
            """
            {
              "width": 1920,
              "height": 1080,
              "targetFps": 60,
              "durationMs": 1000,
              "totalFrames": 60,
              "keyboardEventsCaptured": true
            }
            """);

        var loaded = SessionLoader.Load(temp.Path);

        Assert.True(loaded.Metadata.KeyboardEventsCaptured);
        Assert.False(loaded.Metadata.KeyboardTypingTelemetryCaptured);
    }

    [Fact]
    public void Load_UsesManifestBackedPrimaryVideo_WhenLegacyScreenFileIsAbsent()
    {
        using var temp = new TemporarySessionDirectory();
        File.WriteAllBytes(Path.Combine(temp.Path, "imported.mp4"), Array.Empty<byte>());
        File.WriteAllText(
            Path.Combine(temp.Path, "session_metadata.json"),
            JsonSerializer.Serialize(new SessionMetadata
            {
                Width = 1920,
                Height = 1080,
                TargetFps = 60,
                DurationMs = 1000,
                TotalFrames = 60,
            }, JsonOptions));

        var mediaSources = new SessionMediaSourcesDocument
        {
            Sources =
            [
                SessionMediaSourceResolver.CreateSingleSegmentSource(
                    "imported-screen",
                    SessionMediaSourceResolver.ScreenRole,
                    SessionMediaSourceResolver.ImportedOrigin,
                    "imported.mp4"),
            ],
        };
        mediaSources.Save(temp.Path);
        SessionMediaSourceResolver.CreateCapabilityDocument(mediaSources).Save(temp.Path);

        var loaded = SessionLoader.Load(temp.Path);

        Assert.Equal(Path.Combine(temp.Path, "imported.mp4"), loaded.ScreenVideoPath);
        Assert.True(loaded.Capabilities.HasMediaSourceManifest);
        Assert.True(loaded.Capabilities.HasImportedMedia);
    }

    [Fact]
    public void Load_PopulatesRecordingRuntime_WhenRuntimeDocumentExists()
    {
        using var temp = new TemporarySessionDirectory();
        WriteSessionSkeleton(temp.Path);
        new RecordingRuntimeDocument
        {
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
        }.Save(temp.Path);

        var loaded = SessionLoader.Load(temp.Path);

        Assert.NotNull(loaded.RecordingRuntime);
        Assert.Equal(RecordingRuntimeDocument.FinalizedFinalizeState, loaded.RecordingRuntime!.FinalizeState);
        Assert.Single(loaded.RecordingRuntime.Spans);
    }

    [Fact]
    public void Load_PreservesTrueRegionCaptureRuntime_WhenBoundedPrimaryVideoExists()
    {
        using var temp = new TemporarySessionDirectory();
        WriteSessionSkeleton(temp.Path, width: 960, height: 540);
        new RecordingRuntimeDocument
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
                    DurationMs = 1_000,
                    PrimaryVideoSourceId = "screen-recording",
                },
            ],
        }.Save(temp.Path);

        var loaded = SessionLoader.Load(temp.Path);

        Assert.NotNull(loaded.RecordingRuntime);
        Assert.Equal(RecordingRuntimeDocument.RegionCaptureMode, loaded.RecordingRuntime!.CaptureMode);
        Assert.True(loaded.RecordingRuntime.SelectedRegionAppliedToPrimaryMedia);
        Assert.Equal(960, loaded.Metadata.Width);
        Assert.Equal(540, loaded.Metadata.Height);
    }

    [Fact]
    public void Load_IgnoresCorruptRecordingRuntime_WhenPrimaryMediaRemainsOpenable()
    {
        using var temp = new TemporarySessionDirectory();
        WriteSessionSkeleton(temp.Path);
        File.WriteAllText(RecordingRuntimeDocument.GetPath(temp.Path), "{ broken json");

        var loaded = SessionLoader.Load(temp.Path);

        Assert.Null(loaded.RecordingRuntime);
        Assert.Equal(Path.Combine(temp.Path, "screen.mp4"), loaded.ScreenVideoPath);
    }

    [Fact]
    public void Load_ThrowsClearError_WhenSegmentedPrimaryScreenHasUnreadableRuntime()
    {
        using var temp = new TemporarySessionDirectory();
        File.WriteAllBytes(Path.Combine(temp.Path, "screen-part-1.mp4"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(temp.Path, "screen-part-2.mp4"), Array.Empty<byte>());
        File.WriteAllText(
            Path.Combine(temp.Path, "session_metadata.json"),
            JsonSerializer.Serialize(new SessionMetadata
            {
                Width = 1920,
                Height = 1080,
                TargetFps = 60,
                DurationMs = 2_000,
                TotalFrames = 120,
            }, JsonOptions));

        new SessionMediaSourcesDocument
        {
            Sources =
            [
                new SessionMediaSource
                {
                    Id = "screen-recording",
                    Role = SessionMediaSourceResolver.ScreenRole,
                    Origin = SessionMediaSourceResolver.RecordedOrigin,
                    Segments =
                    [
                        new SessionMediaSegment
                        {
                            RelativePath = "screen-part-1.mp4",
                            StartMs = 0,
                        },
                        new SessionMediaSegment
                        {
                            RelativePath = "screen-part-2.mp4",
                            StartMs = 1000,
                        },
                    ],
                },
            ],
        }.Save(temp.Path);
        File.WriteAllText(RecordingRuntimeDocument.GetPath(temp.Path), "{ broken json");

        var ex = Assert.Throws<InvalidDataException>(() => SessionLoader.Load(temp.Path));
        Assert.Contains("recording_runtime.json", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Load_BuildsRuntimeBackedSegmentedSpans_WhenPrimaryRuntimeIsFinalized()
    {
        using var temp = new TemporarySessionDirectory();
        File.WriteAllBytes(Path.Combine(temp.Path, "screen-part-1.mp4"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(temp.Path, "screen-part-2.mp4"), Array.Empty<byte>());
        File.WriteAllText(
            Path.Combine(temp.Path, "session_metadata.json"),
            JsonSerializer.Serialize(new SessionMetadata
            {
                Width = 1920,
                Height = 1080,
                TargetFps = 60,
                DurationMs = 2_000,
                TotalFrames = 120,
            }, JsonOptions));

        new SessionMediaSourcesDocument
        {
            Sources =
            [
                new SessionMediaSource
                {
                    Id = "screen-recording",
                    Role = SessionMediaSourceResolver.ScreenRole,
                    Origin = SessionMediaSourceResolver.RecordedOrigin,
                    Segments =
                    [
                        new SessionMediaSegment
                        {
                            Id = "screen-recording-segment-001",
                            RelativePath = "screen-part-1.mp4",
                            StartMs = 0,
                            DurationMs = 1_000,
                        },
                        new SessionMediaSegment
                        {
                            Id = "screen-recording-segment-002",
                            RelativePath = "screen-part-2.mp4",
                            StartMs = 1_000,
                            DurationMs = 1_000,
                        },
                    ],
                },
            ],
        }.Save(temp.Path);
        new RecordingRuntimeDocument
        {
            TimelineModel = RecordingRuntimeDocument.SegmentedSpansTimelineModel,
            FinalizeState = RecordingRuntimeDocument.FinalizedFinalizeState,
            Spans =
            [
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = 1_000,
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
        }.Save(temp.Path);

        var loaded = SessionLoader.Load(temp.Path);

        Assert.True(loaded.UsesSegmentedPrimaryVideo);
        Assert.Equal(Path.Combine(temp.Path, "screen-part-1.mp4"), loaded.ScreenVideoPath);
        Assert.Equal(2, loaded.Spans.Count);
        Assert.Equal("screen-recording-segment-001", loaded.Spans[0].PrimaryVideoSegmentId);
        Assert.Equal("screen-recording-segment-002", loaded.Spans[1].PrimaryVideoSegmentId);
    }

    [Fact]
    public void Load_InfersOpenSegmentedSpanDurationFromSessionMetadata_WhenRuntimeIsPending()
    {
        using var temp = new TemporarySessionDirectory();
        File.WriteAllBytes(Path.Combine(temp.Path, "screen-part-1.mp4"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(temp.Path, "screen-part-2.mp4"), Array.Empty<byte>());
        File.WriteAllText(
            Path.Combine(temp.Path, "session_metadata.json"),
            JsonSerializer.Serialize(new SessionMetadata
            {
                Width = 1920,
                Height = 1080,
                TargetFps = 60,
                DurationMs = 5_000,
                TotalFrames = 300,
            }, JsonOptions));

        new SessionMediaSourcesDocument
        {
            Sources =
            [
                new SessionMediaSource
                {
                    Id = "screen-recording",
                    Role = SessionMediaSourceResolver.ScreenRole,
                    Origin = SessionMediaSourceResolver.RecordedOrigin,
                    Segments =
                    [
                        new SessionMediaSegment
                        {
                            Id = "screen-recording-segment-001",
                            RelativePath = "screen-part-1.mp4",
                            StartMs = 0,
                            DurationMs = 2_500,
                        },
                        new SessionMediaSegment
                        {
                            Id = "screen-recording-segment-002",
                            RelativePath = "screen-part-2.mp4",
                            StartMs = 2_500,
                        },
                    ],
                },
            ],
        }.Save(temp.Path);
        new RecordingRuntimeDocument
        {
            TimelineModel = RecordingRuntimeDocument.SegmentedSpansTimelineModel,
            FinalizeState = RecordingRuntimeDocument.PendingFinalizeState,
            Spans =
            [
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = 2_500,
                    PrimaryVideoSourceId = "screen-recording",
                    PrimaryVideoSegmentId = "screen-recording-segment-001",
                },
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-002",
                    StartOffsetMs = 2_500,
                    DurationMs = null,
                    PrimaryVideoSourceId = "screen-recording",
                    PrimaryVideoSegmentId = "screen-recording-segment-002",
                },
            ],
        }.Save(temp.Path);

        var loaded = SessionLoader.Load(temp.Path);

        Assert.Equal(2, loaded.Spans.Count);
        Assert.NotNull(loaded.Spans[1].DurationMs);
        Assert.Equal(2_500, loaded.Spans[1].DurationMs!.Value, 3);
    }

    [Fact]
    public void Load_LeavesMissingOptionalSegmentedAudioFilesDisabledInsteadOfFailingOpen()
    {
        using var temp = new TemporarySessionDirectory();
        File.WriteAllBytes(Path.Combine(temp.Path, "screen-part-1.mp4"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(temp.Path, "screen-part-2.mp4"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(temp.Path, "system-1.wav"), Array.Empty<byte>());
        File.WriteAllText(
            Path.Combine(temp.Path, "session_metadata.json"),
            JsonSerializer.Serialize(new SessionMetadata
            {
                Width = 1920,
                Height = 1080,
                TargetFps = 60,
                DurationMs = 5_000,
                TotalFrames = 300,
            }, JsonOptions));

        new SessionMediaSourcesDocument
        {
            Sources =
            [
                new SessionMediaSource
                {
                    Id = "screen-recording",
                    Role = SessionMediaSourceResolver.ScreenRole,
                    Origin = SessionMediaSourceResolver.RecordedOrigin,
                    Segments =
                    [
                        new SessionMediaSegment
                        {
                            Id = "screen-recording-segment-001",
                            RelativePath = "screen-part-1.mp4",
                            StartMs = 0,
                            DurationMs = 2_500,
                        },
                        new SessionMediaSegment
                        {
                            Id = "screen-recording-segment-002",
                            RelativePath = "screen-part-2.mp4",
                            StartMs = 2_500,
                            DurationMs = 2_500,
                        },
                    ],
                },
                new SessionMediaSource
                {
                    Id = "system-audio-recording",
                    Role = SessionMediaSourceResolver.SystemAudioRole,
                    Origin = SessionMediaSourceResolver.RecordedOrigin,
                    Segments =
                    [
                        new SessionMediaSegment
                        {
                            Id = "system-audio-recording-segment-001",
                            RelativePath = "system-1.wav",
                            StartMs = 0,
                            DurationMs = 2_500,
                        },
                        new SessionMediaSegment
                        {
                            Id = "system-audio-recording-segment-002",
                            RelativePath = "system-2-missing.wav",
                            StartMs = 2_500,
                            DurationMs = 2_500,
                        },
                    ],
                },
            ],
        }.Save(temp.Path);
        new RecordingRuntimeDocument
        {
            TimelineModel = RecordingRuntimeDocument.SegmentedSpansTimelineModel,
            FinalizeState = RecordingRuntimeDocument.FinalizedFinalizeState,
            Spans =
            [
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = 2_500,
                    PrimaryVideoSourceId = "screen-recording",
                    PrimaryVideoSegmentId = "screen-recording-segment-001",
                    SystemAudioSourceId = "system-audio-recording",
                    SystemAudioSegmentId = "system-audio-recording-segment-001",
                },
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-002",
                    StartOffsetMs = 2_500,
                    DurationMs = 2_500,
                    PrimaryVideoSourceId = "screen-recording",
                    PrimaryVideoSegmentId = "screen-recording-segment-002",
                    SystemAudioSourceId = "system-audio-recording",
                    SystemAudioSegmentId = "system-audio-recording-segment-002",
                },
            ],
        }.Save(temp.Path);

        var loaded = SessionLoader.Load(temp.Path);

        Assert.NotNull(loaded.Spans[0].SystemAudioPath);
        Assert.Equal("system-1.wav", Path.GetFileName(loaded.Spans[0].SystemAudioPath));
        Assert.Null(loaded.Spans[1].SystemAudioPath);
    }

    [Fact]
    public void Load_PreservesIntentOnlyRegionSessionsWithoutRuntimeRegionCapture()
    {
        using var temp = new TemporarySessionDirectory();
        WriteSessionSkeleton(temp.Path);
        new SessionProjectSettingsDocument
        {
            InitialExportSettings = new ExportSettings(),
            RecordingCaptureIntent = new RecordingCaptureIntentContract
            {
                Mode = RecordingCaptureIntentContract.RegionMode,
                TargetDisplayName = "Display 1",
                TargetDisplayPixelWidth = 1920,
                TargetDisplayPixelHeight = 1080,
                TargetDisplayScalePercent = 100,
                TargetDisplayVirtualLeft = 0,
                TargetDisplayVirtualTop = 0,
                PixelLeft = 100,
                PixelTop = 120,
                PixelWidth = 800,
                PixelHeight = 600,
                NormalizedLeft = 100d / 1920d,
                NormalizedTop = 120d / 1080d,
                NormalizedWidth = 800d / 1920d,
                NormalizedHeight = 600d / 1080d,
            },
        }.Save(temp.Path);

        var loaded = SessionLoader.Load(temp.Path);

        Assert.NotNull(loaded.RecordingCaptureIntent);
        Assert.Equal(RecordingCaptureIntentContract.RegionMode, loaded.RecordingCaptureIntent!.Mode);
        Assert.Null(loaded.RecordingRuntime);
    }

    private static void WriteSessionSkeleton(string sessionDir, int width = 1920, int height = 1080)
    {
        File.WriteAllBytes(Path.Combine(sessionDir, "screen.mp4"), Array.Empty<byte>());
        File.WriteAllText(
            Path.Combine(sessionDir, "session_metadata.json"),
            JsonSerializer.Serialize(new SessionMetadata
            {
                Width = width,
                Height = height,
                TargetFps = 60,
                DurationMs = 1000,
                TotalFrames = 60,
            }, JsonOptions));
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
