using System.IO.Compression;
using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public sealed class SessionPackageValidatorTests
{
    [Fact]
    public void ValidateArchive_RejectsDuplicateCaseInsensitiveEntries()
    {
        using var temp = new TemporaryDirectory();
        string packagePath = Path.Combine(temp.Path, $"duplicate-case{SessionStoragePaths.SessionPackageFileExtension}");

        CreateArchive(
            packagePath,
            """
            {
              "schema": "screenstudio.session-package",
              "version": { "major": 1, "minor": 0 },
              "packageId": "pkg-1",
              "createdUtc": "2026-04-16T12:00:00Z",
              "sessionRoot": "session",
              "sessionId": "2026-04-16_12-00-00",
              "files": [
                { "path": "session/session_metadata.json", "sizeBytes": 2, "sha256": "44136FA355B3678A1146AD16F7E8649E94FB4FC21FE77E8310C060F61CAAFF8A", "required": true }
              ]
            }
            """,
            ("session/session_metadata.json", "{}"),
            ("session/SESSION_METADATA.json", "{}"));

        using FileStream stream = File.OpenRead(packagePath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

        var ex = Assert.Throws<InvalidDataException>(() => new SessionPackageValidator().ValidateArchive(archive));
        Assert.Contains("duplicate archive entry", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ValidateArchive_RejectsTraversalManifestPath()
    {
        using var temp = new TemporaryDirectory();
        string packagePath = Path.Combine(temp.Path, $"traversal{SessionStoragePaths.SessionPackageFileExtension}");

        CreateArchive(
            packagePath,
            """
            {
              "schema": "screenstudio.session-package",
              "version": { "major": 1, "minor": 0 },
              "packageId": "pkg-2",
              "createdUtc": "2026-04-16T12:00:00Z",
              "sessionRoot": "session",
              "sessionId": "2026-04-16_12-00-00",
              "files": [
                { "path": "session/../evil.txt", "sizeBytes": 4, "sha256": "B5C1FB2EFC6D6B4674C2FDCC48CE01B43A3B7C03763C0C3355DE0099EE0F8C73", "required": true }
              ]
            }
            """,
            ("session/../evil.txt", "evil"));

        using FileStream stream = File.OpenRead(packagePath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

        var ex = Assert.Throws<InvalidDataException>(() => new SessionPackageValidator().ValidateArchive(archive));
        Assert.Contains("escapes the package root", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ValidateArchive_RejectsChecksumMismatch()
    {
        using var temp = new TemporaryDirectory();
        string packagePath = Path.Combine(temp.Path, $"checksum{SessionStoragePaths.SessionPackageFileExtension}");

        CreateArchive(
            packagePath,
            """
            {
              "schema": "screenstudio.session-package",
              "version": { "major": 1, "minor": 0 },
              "packageId": "pkg-3",
              "createdUtc": "2026-04-16T12:00:00Z",
              "sessionRoot": "session",
              "sessionId": "2026-04-16_12-00-00",
              "files": [
                { "path": "session/session_metadata.json", "sizeBytes": 2, "sha256": "0000000000000000000000000000000000000000000000000000000000000000", "required": true }
              ]
            }
            """,
            ("session/session_metadata.json", "{}"));

        using FileStream stream = File.OpenRead(packagePath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

        var ex = Assert.Throws<InvalidDataException>(() => new SessionPackageValidator().ValidateArchive(archive));
        Assert.Contains("checksum", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static void CreateArchive(string archivePath, string manifestJson, params (string Path, string Content)[] entries)
    {
        using FileStream stream = new(archivePath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);

        ZipArchiveEntry manifestEntry = archive.CreateEntry(SessionStoragePaths.SessionPackageManifestFileName);
        using (var writer = new StreamWriter(manifestEntry.Open()))
        {
            writer.Write(manifestJson);
        }

        foreach ((string path, string content) in entries)
        {
            ZipArchiveEntry entry = archive.CreateEntry(path);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }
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
