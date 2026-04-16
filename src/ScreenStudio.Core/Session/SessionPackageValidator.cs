using System.IO.Compression;
using System.Security.Cryptography;

namespace ScreenStudio.Core.Session;

public sealed class SessionPackageValidator
{
    public SessionPackageValidationResult ValidateArchive(ZipArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);

        ZipArchiveEntry manifestEntry = archive.Entries.SingleOrDefault(entry =>
                string.Equals(entry.FullName, SessionStoragePaths.SessionPackageManifestFileName, StringComparison.Ordinal))
            ?? throw new InvalidDataException("Session package manifest is missing.");

        string manifestJson;
        using (var reader = new StreamReader(manifestEntry.Open()))
        {
            manifestJson = reader.ReadToEnd();
        }

        SessionPackageManifest manifest = SessionPackageManifest.FromJson(manifestJson);
        var entriesByPath = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string fullName = entry.FullName.Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(fullName))
                continue;

            if (IsDirectoryEntry(entry))
                continue;

            string normalizedPath = NormalizeArchivePath(fullName);
            if (!entriesByPath.TryAdd(normalizedPath, entry))
                throw new InvalidDataException($"Session package contains duplicate archive entry '{normalizedPath}'.");
        }

        if (!entriesByPath.ContainsKey(SessionStoragePaths.SessionPackageManifestFileName))
            throw new InvalidDataException("Session package manifest entry is missing from the archive.");

        foreach (string archivePath in entriesByPath.Keys)
        {
            if (string.Equals(archivePath, SessionStoragePaths.SessionPackageManifestFileName, StringComparison.Ordinal))
                continue;

            if (!archivePath.StartsWith($"{SessionStoragePaths.SessionPackageSessionRootFolderName}/", StringComparison.Ordinal))
                throw new InvalidDataException($"Unexpected archive entry '{archivePath}'.");
        }

        var manifestFiles = manifest.Files
            .Select(file => new
            {
                Entry = file,
                NormalizedPath = NormalizeArchivePath(file.Path),
            })
            .ToArray();

        foreach (var manifestFile in manifestFiles)
        {
            if (!entriesByPath.TryGetValue(manifestFile.NormalizedPath, out ZipArchiveEntry? archiveEntry))
            {
                throw new InvalidDataException(
                    $"Session package is missing archive entry '{manifestFile.NormalizedPath}'.");
            }

            if (archiveEntry.Length != manifestFile.Entry.SizeBytes)
                throw new InvalidDataException($"Session package entry '{manifestFile.NormalizedPath}' size does not match the manifest.");

            string hash = ComputeSha256Hex(archiveEntry);
            if (!string.Equals(hash, manifestFile.Entry.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Session package entry '{manifestFile.NormalizedPath}' checksum does not match the manifest.");
        }

        foreach (string archivePath in entriesByPath.Keys)
        {
            if (string.Equals(archivePath, SessionStoragePaths.SessionPackageManifestFileName, StringComparison.Ordinal))
                continue;

            if (!manifestFiles.Any(file => string.Equals(file.NormalizedPath, archivePath, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"Archive entry '{archivePath}' is not declared in the session package manifest.");
        }

        bool hasMetadata = manifestFiles.Any(file =>
            string.Equals(file.NormalizedPath, GetArchiveSessionPath(SessionStoragePaths.SessionMetadataFileName), StringComparison.OrdinalIgnoreCase));
        if (!hasMetadata)
            throw new InvalidDataException("Session package does not include session_metadata.json.");

        return new SessionPackageValidationResult(manifest, manifestFiles.Select(file => file.NormalizedPath).ToArray());
    }

    public SessionPackageStagedValidationResult ValidateStagedSession(string stagedSessionDir)
    {
        if (string.IsNullOrWhiteSpace(stagedSessionDir))
            throw new ArgumentException("Staged session directory is required.", nameof(stagedSessionDir));

        SessionLibraryEntry? entry = SessionLibraryDiscoveryService.InspectSessionDirectory(stagedSessionDir);
        if (entry is null)
            throw new InvalidDataException("Extracted package does not contain a recognizable session.");

        if (entry.Status != SessionLibraryEntryStatus.Valid)
            throw new InvalidDataException(entry.StatusDetail);

        return new SessionPackageStagedValidationResult(entry);
    }

    public static string NormalizeArchivePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidDataException("Session package path is required.");

        string normalized = path.Replace('\\', '/').Trim();
        if (string.IsNullOrWhiteSpace(normalized))
            throw new InvalidDataException("Session package path is invalid.");

        string[] parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            throw new InvalidDataException($"Session package path '{path}' is invalid.");

        if (normalized.StartsWith("/", StringComparison.Ordinal)
            || normalized.StartsWith("./", StringComparison.Ordinal)
            || normalized.Contains(':', StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Session package path '{path}' is not relative.");
        }

        if (parts.Any(part => part is "." or ".."))
            throw new InvalidDataException($"Session package path '{path}' escapes the package root.");

        return string.Join('/', parts);
    }

    public static string GetArchiveSessionPath(string sessionRelativePath)
        => $"{SessionStoragePaths.SessionPackageSessionRootFolderName}/{NormalizeArchivePath(sessionRelativePath)}";

    public static string ComputeSha256Hex(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return ComputeSha256Hex(stream);
    }

    private static string ComputeSha256Hex(ZipArchiveEntry entry)
    {
        using Stream stream = entry.Open();
        return ComputeSha256Hex(stream);
    }

    private static string ComputeSha256Hex(Stream stream)
    {
        using var sha256 = SHA256.Create();
        byte[] hash = sha256.ComputeHash(stream);
        return Convert.ToHexString(hash);
    }

    private static bool IsDirectoryEntry(ZipArchiveEntry entry)
        => entry.FullName.EndsWith("/", StringComparison.Ordinal)
            || entry.FullName.EndsWith("\\", StringComparison.Ordinal);
}

public sealed record SessionPackageValidationResult(
    SessionPackageManifest Manifest,
    IReadOnlyList<string> ManifestArchivePaths);

public sealed record SessionPackageStagedValidationResult(
    SessionLibraryEntry SessionEntry);
