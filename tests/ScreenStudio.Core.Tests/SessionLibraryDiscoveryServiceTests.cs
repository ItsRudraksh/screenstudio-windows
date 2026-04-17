using System.Text.Json;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public sealed class SessionLibraryDiscoveryServiceTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    [Fact]
    public void Discover_ReturnsEmpty_WhenRootDoesNotExist()
    {
        using var temp = new TemporaryDirectory(createDirectory: false);
        var service = new SessionLibraryDiscoveryService(temp.Path);

        var entries = service.Discover();

        Assert.Empty(entries);
    }

    [Fact]
    public void Discover_ReturnsValidEntry_ForOlderSessionWithoutReusableSettings()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        WriteScreenVideo(sessionDir);
        WriteMetadata(sessionDir, DateTime.UtcNow, durationMs: 15_000, width: 1920, height: 1080, webcamCaptured: true);

        var service = new SessionLibraryDiscoveryService(temp.Path);

        SessionLibraryEntry entry = Assert.Single(service.Discover());
        Assert.Equal(SessionLibraryEntryStatus.Valid, entry.Status);
        Assert.True(entry.CanOpen);
        Assert.False(entry.HasReusableSettings);
        Assert.True(entry.HasWebcam);
        Assert.Equal("1920 x 1080 · 0:15 · Webcam", entry.DisplaySummary);
    }

    [Fact]
    public void Discover_ReturnsIncomplete_WhenScreenVideoIsMissing()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        WriteMetadata(sessionDir, DateTime.UtcNow, durationMs: 3_000, width: 1280, height: 720);

        var service = new SessionLibraryDiscoveryService(temp.Path);

        SessionLibraryEntry entry = Assert.Single(service.Discover());
        Assert.Equal(SessionLibraryEntryStatus.Incomplete, entry.Status);
        Assert.False(entry.CanOpen);
        Assert.Equal("Missing primary video.", entry.StatusDetail);
    }

    [Fact]
    public void Discover_ReturnsIncomplete_WhenMetadataIsMissing()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        WriteScreenVideo(sessionDir);

        var service = new SessionLibraryDiscoveryService(temp.Path);

        SessionLibraryEntry entry = Assert.Single(service.Discover());
        Assert.Equal(SessionLibraryEntryStatus.Incomplete, entry.Status);
        Assert.False(entry.CanOpen);
        Assert.Equal("Missing session_metadata.json.", entry.StatusDetail);
    }

    [Fact]
    public void Discover_ReturnsCorrupt_WhenMetadataCannotBeRead()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        WriteScreenVideo(sessionDir);
        File.WriteAllText(Path.Combine(sessionDir, SessionStoragePaths.SessionMetadataFileName), "{ broken json");

        var service = new SessionLibraryDiscoveryService(temp.Path);

        SessionLibraryEntry entry = Assert.Single(service.Discover());
        Assert.Equal(SessionLibraryEntryStatus.Corrupt, entry.Status);
        Assert.False(entry.CanOpen);
        Assert.Equal("session_metadata.json could not be read.", entry.StatusDetail);
    }

    [Fact]
    public void Discover_ReturnsInterrupted_WhenLifecycleMarkerExistsWithoutArtifacts()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        WriteLifecycleMarker(
            sessionDir,
            RecordingLifecycleState.Starting,
            updatedUtc: new DateTime(2026, 4, 14, 12, 0, 5, DateTimeKind.Utc),
            recordingStartTimeUtc: new DateTime(2026, 4, 14, 12, 0, 0, DateTimeKind.Utc));

        var service = new SessionLibraryDiscoveryService(temp.Path);

        SessionLibraryEntry entry = Assert.Single(service.Discover());
        Assert.Equal(SessionLibraryEntryStatus.Incomplete, entry.Status);
        Assert.True(entry.IsInterrupted);
        Assert.Equal("Interrupted", entry.DisplayStatus);
        Assert.Equal("Interrupted while starting recording.", entry.StatusDetail);
        Assert.Equal(new DateTime(2026, 4, 14, 12, 0, 0, DateTimeKind.Utc), entry.SessionStartTimeUtc);
        Assert.Equal(new DateTime(2026, 4, 14, 12, 0, 0, DateTimeKind.Utc), entry.SortTimestampUtc);
    }

    [Fact]
    public void Discover_ReturnsInterrupted_WhenVideoExistsButMetadataIsMissing()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        WriteScreenVideo(sessionDir);
        WriteLifecycleMarker(
            sessionDir,
            RecordingLifecycleState.Recording,
            updatedUtc: new DateTime(2026, 4, 14, 12, 0, 10, DateTimeKind.Utc),
            recordingStartTimeUtc: new DateTime(2026, 4, 14, 12, 0, 0, DateTimeKind.Utc));

        var service = new SessionLibraryDiscoveryService(temp.Path);

        SessionLibraryEntry entry = Assert.Single(service.Discover());
        Assert.Equal(SessionLibraryEntryStatus.Incomplete, entry.Status);
        Assert.True(entry.IsInterrupted);
        Assert.False(entry.CanOpen);
        Assert.Equal("Recording was interrupted before finalization completed.", entry.StatusDetail);
    }

    [Fact]
    public void Discover_ReturnsPausedInterruptedStatus_WhenLifecycleMarkerShowsPaused()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        WriteScreenVideo(sessionDir);
        WriteLifecycleMarker(
            sessionDir,
            RecordingLifecycleState.Paused,
            updatedUtc: new DateTime(2026, 4, 14, 12, 0, 10, DateTimeKind.Utc),
            recordingStartTimeUtc: new DateTime(2026, 4, 14, 12, 0, 0, DateTimeKind.Utc));

        var service = new SessionLibraryDiscoveryService(temp.Path);

        SessionLibraryEntry entry = Assert.Single(service.Discover());
        Assert.Equal(SessionLibraryEntryStatus.Incomplete, entry.Status);
        Assert.Equal("Recording was interrupted while paused.", entry.StatusDetail);
    }

    [Fact]
    public void Discover_ReturnsResumingInterruptedStatus_WhenLifecycleMarkerShowsResuming()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        WriteScreenVideo(sessionDir);
        WriteLifecycleMarker(
            sessionDir,
            RecordingLifecycleState.Resuming,
            updatedUtc: new DateTime(2026, 4, 14, 12, 0, 10, DateTimeKind.Utc),
            recordingStartTimeUtc: new DateTime(2026, 4, 14, 12, 0, 0, DateTimeKind.Utc));

        var service = new SessionLibraryDiscoveryService(temp.Path);

        SessionLibraryEntry entry = Assert.Single(service.Discover());
        Assert.Equal(SessionLibraryEntryStatus.Incomplete, entry.Status);
        Assert.Equal("Recording was interrupted while resuming.", entry.StatusDetail);
    }

    [Fact]
    public void Discover_ReturnsInterruptedPausedStatus_ForSegmentedPendingRuntimeWithLifecycleMarker()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        File.WriteAllBytes(Path.Combine(sessionDir, "screen-part-1.mp4"), Array.Empty<byte>());
        WriteMetadata(sessionDir, DateTime.UtcNow, durationMs: 2_000, width: 1280, height: 720);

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
                        },
                    ],
                },
            ],
        }.Save(sessionDir);
        new RecordingRuntimeDocument
        {
            FinalizeState = RecordingRuntimeDocument.PendingFinalizeState,
            Spans =
            [
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = null,
                    PrimaryVideoSourceId = "screen-recording",
                },
            ],
        }.Save(sessionDir);
        WriteLifecycleMarker(
            sessionDir,
            RecordingLifecycleState.Paused,
            updatedUtc: DateTime.UtcNow,
            recordingStartTimeUtc: DateTime.UtcNow.AddSeconds(-2));

        var service = new SessionLibraryDiscoveryService(temp.Path);

        SessionLibraryEntry entry = Assert.Single(service.Discover());
        Assert.Equal(SessionLibraryEntryStatus.Incomplete, entry.Status);
        Assert.True(entry.IsInterrupted);
        Assert.Equal("Recording was interrupted while paused.", entry.StatusDetail);
    }

    [Fact]
    public void Discover_ReturnsIncomplete_WhenRuntimeIsPendingWithoutLifecycleMarker()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        WriteScreenVideo(sessionDir);
        WriteMetadata(sessionDir, DateTime.UtcNow, durationMs: 2_000, width: 1280, height: 720);
        new RecordingRuntimeDocument
        {
            FinalizeState = RecordingRuntimeDocument.PendingFinalizeState,
            Spans =
            [
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = null,
                    PrimaryVideoSourceId = "screen-recording",
                },
            ],
        }.Save(sessionDir);

        var service = new SessionLibraryDiscoveryService(temp.Path);

        SessionLibraryEntry entry = Assert.Single(service.Discover());
        Assert.Equal(SessionLibraryEntryStatus.Incomplete, entry.Status);
        Assert.False(entry.CanOpen);
        Assert.Equal("Recording runtime is still pending finalization.", entry.StatusDetail);
    }

    [Fact]
    public void Discover_ReturnsInterruptedFinalizingStatus_WhenLifecycleMarkerRemainsAfterArtifactsExist()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        WriteScreenVideo(sessionDir);
        WriteMetadata(sessionDir, DateTime.UtcNow, durationMs: 2_000, width: 1280, height: 720);
        WriteLifecycleMarker(
            sessionDir,
            RecordingLifecycleState.Finalizing,
            updatedUtc: DateTime.UtcNow,
            recordingStartTimeUtc: DateTime.UtcNow.AddSeconds(-2));

        var service = new SessionLibraryDiscoveryService(temp.Path);

        SessionLibraryEntry entry = Assert.Single(service.Discover());
        Assert.Equal(SessionLibraryEntryStatus.Incomplete, entry.Status);
        Assert.True(entry.IsInterrupted);
        Assert.Equal("Interrupted while finalizing recording.", entry.StatusDetail);
    }

    [Fact]
    public void Discover_ReturnsCorrupt_WhenLifecycleMarkerCannotBeRead()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        File.WriteAllText(Path.Combine(sessionDir, SessionStoragePaths.RecordingLifecycleFileName), "{ broken json");

        var service = new SessionLibraryDiscoveryService(temp.Path);

        SessionLibraryEntry entry = Assert.Single(service.Discover());
        Assert.Equal(SessionLibraryEntryStatus.Corrupt, entry.Status);
        Assert.False(entry.CanOpen);
        Assert.Equal("recording_lifecycle.json could not be read.", entry.StatusDetail);
    }

    [Fact]
    public void Discover_ReturnsValidEntry_ForManifestBackedImportedPrimaryVideo()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        File.WriteAllBytes(Path.Combine(sessionDir, "imported.mp4"), Array.Empty<byte>());
        WriteMetadata(sessionDir, DateTime.UtcNow, durationMs: 4_000, width: 1920, height: 1080);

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
        mediaSources.Save(sessionDir);
        SessionMediaSourceResolver.CreateCapabilityDocument(mediaSources).Save(sessionDir);

        var service = new SessionLibraryDiscoveryService(temp.Path);

        SessionLibraryEntry entry = Assert.Single(service.Discover());
        Assert.Equal(SessionLibraryEntryStatus.Valid, entry.Status);
        Assert.True(entry.CanOpen);
    }

    [Fact]
    public void Discover_ReturnsIncomplete_WhenSegmentedPrimaryMediaHasNoRuntimeManifest()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        File.WriteAllBytes(Path.Combine(sessionDir, "screen-part-1.mp4"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(sessionDir, "screen-part-2.mp4"), Array.Empty<byte>());
        WriteMetadata(sessionDir, DateTime.UtcNow, durationMs: 4_000, width: 1920, height: 1080);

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
                            StartMs = 2000,
                        },
                    ],
                },
            ],
        }.Save(sessionDir);
        new SessionCapabilitiesDocument
        {
            Media = new SessionMediaCapabilityFlags
            {
                UsesMediaSourceManifest = true,
                HasRecordedMedia = true,
                HasSegmentedMedia = true,
            },
        }.Save(sessionDir);

        var service = new SessionLibraryDiscoveryService(temp.Path);

        SessionLibraryEntry entry = Assert.Single(service.Discover());
        Assert.Equal(SessionLibraryEntryStatus.Incomplete, entry.Status);
        Assert.False(entry.CanOpen);
        Assert.Equal("Segmented primary media requires recording_runtime.json.", entry.StatusDetail);
    }

    [Fact]
    public void Discover_ReturnsValid_WhenSegmentedPrimaryMediaHasFinalizedRuntime()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        File.WriteAllBytes(Path.Combine(sessionDir, "screen-part-1.mp4"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(sessionDir, "screen-part-2.mp4"), Array.Empty<byte>());
        WriteMetadata(sessionDir, DateTime.UtcNow, durationMs: 4_000, width: 1920, height: 1080);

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
                            DurationMs = 2_000,
                        },
                        new SessionMediaSegment
                        {
                            Id = "screen-recording-segment-002",
                            RelativePath = "screen-part-2.mp4",
                            StartMs = 2_000,
                            DurationMs = 2_000,
                        },
                    ],
                },
            ],
        }.Save(sessionDir);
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
                    DurationMs = 2_000,
                    PrimaryVideoSourceId = "screen-recording",
                    PrimaryVideoSegmentId = "screen-recording-segment-001",
                },
                new RecordingRuntimeSpanDocument
                {
                    Id = "span-002",
                    StartOffsetMs = 2_000,
                    DurationMs = 2_000,
                    PrimaryVideoSourceId = "screen-recording",
                    PrimaryVideoSegmentId = "screen-recording-segment-002",
                },
            ],
        }.Save(sessionDir);

        var service = new SessionLibraryDiscoveryService(temp.Path);

        SessionLibraryEntry entry = Assert.Single(service.Discover());
        Assert.Equal(SessionLibraryEntryStatus.Valid, entry.Status);
        Assert.True(entry.CanOpen);
        Assert.Equal("Ready to open.", entry.StatusDetail);
    }

    [Fact]
    public void IsSessionDirectoryOpenable_ReturnsTrue_ForValidSession()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        WriteScreenVideo(sessionDir);
        WriteMetadata(sessionDir, DateTime.UtcNow, durationMs: 4_000, width: 1920, height: 1080);

        Assert.True(SessionLibraryDiscoveryService.IsSessionDirectoryOpenable(sessionDir));
    }

    [Fact]
    public void IsSessionDirectoryOpenable_ReturnsFalse_ForIncompleteSessionDirectory()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        WriteMetadata(sessionDir, DateTime.UtcNow, durationMs: 4_000, width: 1920, height: 1080);

        Assert.True(Directory.Exists(sessionDir));
        Assert.False(SessionLibraryDiscoveryService.IsSessionDirectoryOpenable(sessionDir));
    }

    [Fact]
    public void IsSessionDirectoryOpenable_ReturnsFalse_ForCorruptSessionDirectory()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_12-00-00");
        WriteScreenVideo(sessionDir);
        File.WriteAllText(Path.Combine(sessionDir, SessionStoragePaths.SessionMetadataFileName), "{ broken json");

        Assert.True(Directory.Exists(sessionDir));
        Assert.False(SessionLibraryDiscoveryService.IsSessionDirectoryOpenable(sessionDir));
    }

    [Fact]
    public void Discover_SortsNewestFirst_UsingMetadataStartTime()
    {
        using var temp = new TemporaryDirectory();
        string olderSessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_10-00-00");
        WriteScreenVideo(olderSessionDir);
        WriteMetadata(olderSessionDir, new DateTime(2026, 4, 14, 10, 0, 0, DateTimeKind.Utc), durationMs: 1_000, width: 1280, height: 720);

        string newerSessionDir = CreateSessionDirectory(temp.Path, "2026-04-14_11-00-00");
        WriteScreenVideo(newerSessionDir);
        WriteMetadata(newerSessionDir, new DateTime(2026, 4, 14, 11, 0, 0, DateTimeKind.Utc), durationMs: 1_000, width: 1280, height: 720);
        new SessionProjectSettingsDocument
        {
            InitialExportSettings = new ExportSettings
            {
                PlatformExportPreset = PlatformExportPreset.YouTube,
                OutputLayoutPreset = OutputLayoutPreset.SourceDefault,
                OutputWidth = 1920,
                OutputHeight = 1080,
                OutputFps = 60,
                OutputBitrateMbps = 20,
                OutputFormat = ExportFormat.Mp4,
            },
        }.Save(newerSessionDir);

        var service = new SessionLibraryDiscoveryService(temp.Path);

        var entries = service.Discover();
        Assert.Equal(2, entries.Count);
        Assert.Equal("2026-04-14_11-00-00", entries[0].SessionId);
        Assert.True(entries[0].HasReusableSettings);
        Assert.Equal("2026-04-14_10-00-00", entries[1].SessionId);
    }

    private static string CreateSessionDirectory(string rootDir, string sessionId)
    {
        string sessionDir = Path.Combine(rootDir, sessionId);
        Directory.CreateDirectory(sessionDir);
        return sessionDir;
    }

    private static void WriteScreenVideo(string sessionDir)
        => File.WriteAllBytes(Path.Combine(sessionDir, SessionStoragePaths.ScreenVideoFileName), Array.Empty<byte>());

    private static void WriteMetadata(
        string sessionDir,
        DateTime startTimeUtc,
        double durationMs,
        int width,
        int height,
        bool webcamCaptured = false)
    {
        File.WriteAllText(
            Path.Combine(sessionDir, SessionStoragePaths.SessionMetadataFileName),
            JsonSerializer.Serialize(new SessionMetadata
            {
                Width = width,
                Height = height,
                TargetFps = 60,
                DurationMs = durationMs,
                TotalFrames = Math.Max(1, (int)(durationMs / 1000.0 * 60)),
                StartTimeUtc = startTimeUtc,
                WebcamCaptured = webcamCaptured,
            }, JsonOptions));
    }

    private static void WriteLifecycleMarker(
        string sessionDir,
        RecordingLifecycleState state,
        DateTime updatedUtc,
        DateTime? recordingStartTimeUtc = null)
    {
        new RecordingLifecycleMarkerStore().Save(sessionDir, new RecordingLifecycleMarker
        {
            State = state,
            UpdatedUtc = updatedUtc,
            RecordingStartTimeUtc = recordingStartTimeUtc,
        });
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory(bool createDirectory = true)
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "ScreenStudio.Core.Tests",
                Guid.NewGuid().ToString("N"));

            if (createDirectory)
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
