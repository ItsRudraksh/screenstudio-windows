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

    private static void WriteSessionSkeleton(string sessionDir)
    {
        File.WriteAllBytes(Path.Combine(sessionDir, "screen.mp4"), Array.Empty<byte>());
        File.WriteAllText(
            Path.Combine(sessionDir, "session_metadata.json"),
            JsonSerializer.Serialize(new SessionMetadata
            {
                Width = 1920,
                Height = 1080,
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
