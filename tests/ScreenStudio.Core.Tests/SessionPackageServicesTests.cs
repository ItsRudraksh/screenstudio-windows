using System.IO.Compression;
using System.Text.Json;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public sealed class SessionPackageServicesTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    [Fact]
    public void ExportAndImport_RoundTripsLegacyRecordedSession()
    {
        using var temp = new TemporaryDirectory();
        string sourceRoot = Path.Combine(temp.Path, "source");
        string importRoot = Path.Combine(temp.Path, "imported");
        Directory.CreateDirectory(sourceRoot);
        Directory.CreateDirectory(importRoot);

        string sessionDir = CreateSessionDirectory(sourceRoot, "2026-04-16_12-00-00");
        WriteScreenVideo(sessionDir);
        WriteMetadata(sessionDir, new DateTime(2026, 4, 16, 12, 0, 0, DateTimeKind.Utc), 5000, 1920, 1080);
        File.WriteAllText(Path.Combine(sessionDir, SessionStoragePaths.TimelineEditsFileName), "{}");

        string packagePath = Path.Combine(temp.Path, $"legacy{SessionStoragePaths.SessionPackageFileExtension}");
        var exportService = new SessionPackageExportService();
        SessionPackageExportResult exportResult = exportService.Export(sessionDir, packagePath);

        var importService = new SessionPackageImportService(importRoot);
        SessionPackageImportResult importResult = importService.Import(exportResult.PackagePath);

        Assert.True(File.Exists(exportResult.PackagePath));
        Assert.Equal("2026-04-16_12-00-00", Path.GetFileName(importResult.SessionDirectory));
        Assert.True(SessionLibraryDiscoveryService.IsSessionDirectoryOpenable(importResult.SessionDirectory));
        Assert.Empty(importResult.OmittedExternalAssets);
        Assert.True(File.Exists(Path.Combine(importResult.SessionDirectory, SessionStoragePaths.TimelineEditsFileName)));
    }

    [Fact]
    public void Import_CreatesCopyDirectory_WhenSessionIdAlreadyExists()
    {
        using var temp = new TemporaryDirectory();
        string sourceRoot = Path.Combine(temp.Path, "source");
        string importRoot = Path.Combine(temp.Path, "imported");
        Directory.CreateDirectory(sourceRoot);
        Directory.CreateDirectory(importRoot);

        string sessionDir = CreateImportedVideoSession(sourceRoot, "2026-04-16_13-00-00");
        string packagePath = Path.Combine(temp.Path, $"duplicate{SessionStoragePaths.SessionPackageFileExtension}");
        new SessionPackageExportService().Export(sessionDir, packagePath);

        var importService = new SessionPackageImportService(importRoot);
        SessionPackageImportResult firstImport = importService.Import(packagePath);
        SessionPackageImportResult secondImport = importService.Import(packagePath);

        Assert.Equal("2026-04-16_13-00-00", Path.GetFileName(firstImport.SessionDirectory));
        Assert.Equal("2026-04-16_13-00-00_import-01", Path.GetFileName(secondImport.SessionDirectory));
        Assert.True(SessionLibraryDiscoveryService.IsSessionDirectoryOpenable(secondImport.SessionDirectory));
    }

    [Fact]
    public void Export_ReportsMachineLocalAssetsFromInitialExportSettings()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = CreateSessionDirectory(temp.Path, "2026-04-16_14-00-00");
        WriteScreenVideo(sessionDir);
        WriteMetadata(sessionDir, new DateTime(2026, 4, 16, 14, 0, 0, DateTimeKind.Utc), 5000, 1920, 1080);

        new SessionProjectSettingsDocument
        {
            InitialExportSettings = new ExportSettings
            {
                BackgroundImagePath = Path.Combine(temp.Path, "assets", "background.png"),
                CustomCursorImagePath = Path.Combine(temp.Path, "assets", "cursor.png"),
                BackgroundMusicPath = Path.Combine(temp.Path, "assets", "music.mp3"),
            },
        }.Save(sessionDir);

        string packagePath = Path.Combine(temp.Path, $"assets{SessionStoragePaths.SessionPackageFileExtension}");
        SessionPackageExportResult result = new SessionPackageExportService().Export(sessionDir, packagePath);

        Assert.Equal(3, result.Manifest.OmittedExternalAssets.Count);
        Assert.Contains(result.Manifest.OmittedExternalAssets, asset => asset.SettingName == nameof(ExportSettings.BackgroundImagePath));
        Assert.Contains(result.Manifest.OmittedExternalAssets, asset => asset.SettingName == nameof(ExportSettings.CustomCursorImagePath));
        Assert.Contains(result.Manifest.OmittedExternalAssets, asset => asset.SettingName == nameof(ExportSettings.BackgroundMusicPath));
    }

    private static string CreateImportedVideoSession(string rootDir, string sessionId)
    {
        string sessionDir = CreateSessionDirectory(rootDir, sessionId);
        string importedVideoRelativePath = SessionStoragePaths.GetImportedPrimaryVideoRelativePath(".mp4");
        string importedVideoPath = Path.Combine(sessionDir, importedVideoRelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(importedVideoPath)!);
        File.WriteAllBytes(importedVideoPath, Array.Empty<byte>());
        WriteMetadata(sessionDir, new DateTime(2026, 4, 16, 13, 0, 0, DateTimeKind.Utc), 7000, 1280, 720);

        var mediaSources = new SessionMediaSourcesDocument
        {
            Sources =
            [
                SessionMediaSourceResolver.CreateSingleSegmentSource(
                    "imported-primary-video",
                    SessionMediaSourceResolver.ScreenRole,
                    SessionMediaSourceResolver.ImportedOrigin,
                    importedVideoRelativePath),
            ],
        };
        mediaSources.Save(sessionDir);
        SessionMediaSourceResolver.CreateCapabilityDocument(mediaSources).Save(sessionDir);

        return sessionDir;
    }

    private static string CreateSessionDirectory(string rootDir, string sessionId)
    {
        string sessionDir = Path.Combine(rootDir, sessionId);
        Directory.CreateDirectory(sessionDir);
        return sessionDir;
    }

    private static void WriteScreenVideo(string sessionDir)
        => File.WriteAllBytes(Path.Combine(sessionDir, SessionStoragePaths.ScreenVideoFileName), Array.Empty<byte>());

    private static void WriteMetadata(string sessionDir, DateTime startTimeUtc, double durationMs, int width, int height)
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
            }, JsonOptions));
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
