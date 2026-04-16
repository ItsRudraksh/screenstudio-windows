using System.Text.Json;
using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public sealed class SessionVideoImportServiceTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    [Fact]
    public void ImportVideo_CreatesManifestBackedImportedSession()
    {
        using var temp = new TemporaryDirectory();
        string sourceVideoPath = Path.Combine(temp.Path, "clip.mp4");
        File.WriteAllBytes(sourceVideoPath, [1, 2, 3, 4]);

        var service = new SessionVideoImportService(
            temp.Path,
            _ => new VideoImportProbeResult(
                Width: 1920,
                Height: 1080,
                TargetFps: 30,
                TotalFrames: 300,
                DurationMs: 10_000,
                HasEmbeddedAudio: true),
            utcNow: () => new DateTime(2026, 4, 16, 10, 0, 0, DateTimeKind.Utc),
            localNow: () => new DateTime(2026, 4, 16, 15, 30, 0, DateTimeKind.Local));

        SessionVideoImportResult result = service.ImportVideo(sourceVideoPath);

        Assert.True(Directory.Exists(result.SessionDirectory));
        Assert.True(File.Exists(result.ImportedVideoPath));
        Assert.Equal(Path.Combine(result.SessionDirectory, "media", "primary.mp4"), result.ImportedVideoPath);

        string metadataPath = Path.Combine(result.SessionDirectory, SessionStoragePaths.SessionMetadataFileName);
        SessionMetadata metadata = JsonSerializer.Deserialize<SessionMetadata>(File.ReadAllText(metadataPath), JsonOptions)!;
        Assert.Equal(1920, metadata.Width);
        Assert.Equal(1080, metadata.Height);
        Assert.Equal(30, metadata.TargetFps);
        Assert.Equal(300, metadata.TotalFrames);
        Assert.Equal(10_000, metadata.DurationMs);
        Assert.True(metadata.ImportedPrimaryAudioAvailable);
        Assert.False(metadata.SystemAudioCaptured);
        Assert.False(metadata.MicAudioCaptured);
        Assert.False(metadata.WebcamCaptured);

        SessionMediaSourcesDocument mediaSources = SessionMediaSourcesDocument.Load(
            SessionMediaSourcesDocument.GetPath(result.SessionDirectory));
        SessionMediaSource mediaSource = Assert.Single(mediaSources.Sources);
        Assert.Equal(SessionMediaSourceResolver.ScreenRole, mediaSource.Role);
        Assert.Equal(SessionMediaSourceResolver.ImportedOrigin, mediaSource.Origin);
        Assert.Equal(Path.Combine("media", "primary.mp4"), mediaSource.Segments[0].RelativePath);

        SessionCapabilitiesDocument capabilities = SessionCapabilitiesDocument.Load(
            SessionCapabilitiesDocument.GetPath(result.SessionDirectory));
        Assert.True(capabilities.Media.UsesMediaSourceManifest);
        Assert.True(capabilities.Media.HasImportedMedia);
        Assert.False(capabilities.Media.HasRecordedMedia);
        Assert.False(capabilities.Media.HasSegmentedMedia);
    }

    [Fact]
    public void ImportVideo_CleansUpPartialSession_WhenWriteFails()
    {
        using var temp = new TemporaryDirectory();
        string sourceVideoPath = Path.Combine(temp.Path, "clip.mp4");
        File.WriteAllBytes(sourceVideoPath, [1, 2, 3, 4]);

        var service = new SessionVideoImportService(
            temp.Path,
            _ => throw new InvalidDataException("Probe failed."),
            utcNow: () => new DateTime(2026, 4, 16, 10, 0, 0, DateTimeKind.Utc),
            localNow: () => new DateTime(2026, 4, 16, 15, 30, 0, DateTimeKind.Local));

        Assert.Throws<InvalidDataException>(() => service.ImportVideo(sourceVideoPath));

        string[] sessionDirectories = Directory.GetDirectories(temp.Path);
        Assert.DoesNotContain(sessionDirectories, path =>
            Path.GetFileName(path).StartsWith("2026-04-16_15-30-00", StringComparison.Ordinal));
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
