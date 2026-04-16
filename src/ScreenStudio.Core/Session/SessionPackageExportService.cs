using System.IO.Compression;
using System.Reflection;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Session;

public sealed class SessionPackageExportService
{
    private readonly SessionPackageValidator _validator;
    private readonly Func<DateTime> _utcNow;

    public SessionPackageExportService(
        SessionPackageValidator? validator = null,
        Func<DateTime>? utcNow = null)
    {
        _validator = validator ?? new SessionPackageValidator();
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public SessionPackageExportResult Export(string sessionDir, string destinationPackagePath)
    {
        if (string.IsNullOrWhiteSpace(sessionDir))
            throw new ArgumentException("Session directory is required.", nameof(sessionDir));

        if (string.IsNullOrWhiteSpace(destinationPackagePath))
            throw new ArgumentException("Destination package path is required.", nameof(destinationPackagePath));

        string fullSessionDir = Path.GetFullPath(sessionDir);
        if (!Directory.Exists(fullSessionDir))
            throw new DirectoryNotFoundException($"Session directory not found: {fullSessionDir}");

        string fullDestinationPath = Path.GetFullPath(destinationPackagePath);
        string? destinationDirectory = Path.GetDirectoryName(fullDestinationPath);
        if (string.IsNullOrWhiteSpace(destinationDirectory))
            throw new InvalidDataException("Destination package path is invalid.");

        Directory.CreateDirectory(destinationDirectory);

        ResolvedSessionMedia media = SessionMediaSourceResolver.Resolve(fullSessionDir);
        string primaryVideoPath = RequirePrimaryVideoPath(fullSessionDir, media);
        string primaryVideoRelativePath = Path.GetRelativePath(fullSessionDir, primaryVideoPath);

        var files = Directory.GetFiles(fullSessionDir, "*", SearchOption.AllDirectories)
            .Select(path => BuildFileSpec(fullSessionDir, path, primaryVideoRelativePath))
            .OrderBy(file => file.ArchivePath, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (files.Length == 0)
            throw new InvalidDataException("Session directory does not contain any files to package.");

        SessionPackageManifest manifest = new()
        {
            Version = new SessionPackageVersion(),
            PackageId = Guid.NewGuid().ToString("N"),
            CreatedUtc = _utcNow(),
            SessionRoot = SessionStoragePaths.SessionPackageSessionRootFolderName,
            SessionId = Path.GetFileName(fullSessionDir),
            ExportedWithAppVersion = GetAppVersion(),
            Files = files
                .Select(file => new SessionPackageFileEntry
                {
                    Path = file.ArchivePath,
                    SizeBytes = file.SizeBytes,
                    Sha256 = file.Sha256,
                    Required = file.Required,
                })
                .ToArray(),
            OmittedExternalAssets = FindOmittedExternalAssets(fullSessionDir),
        };

        string tempPath = Path.Combine(destinationDirectory, $"{Guid.NewGuid():N}{SessionStoragePaths.SessionPackageFileExtension}.tmp");
        try
        {
            using (FileStream fileStream = new(tempPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            using (var archive = new ZipArchive(fileStream, ZipArchiveMode.Create, leaveOpen: false))
            {
                ZipArchiveEntry manifestEntry = archive.CreateEntry(SessionStoragePaths.SessionPackageManifestFileName, CompressionLevel.Optimal);
                using (var writer = new StreamWriter(manifestEntry.Open()))
                {
                    writer.Write(manifest.ToJson());
                }

                foreach (ExportFileSpec file in files)
                {
                    ZipArchiveEntry entry = archive.CreateEntry(file.ArchivePath, CompressionLevel.Optimal);
                    using Stream destination = entry.Open();
                    using FileStream source = File.OpenRead(file.FullPath);
                    source.CopyTo(destination);
                }
            }

            if (File.Exists(fullDestinationPath))
                File.Delete(fullDestinationPath);

            File.Move(tempPath, fullDestinationPath);
            return new SessionPackageExportResult(fullDestinationPath, manifest);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch
            {
            }

            throw;
        }
    }

    private static string RequirePrimaryVideoPath(string sessionDir, ResolvedSessionMedia media)
    {
        if (media.PrimaryScreenSource?.TryGetContinuousPath(out string? fullPath) == true && fullPath is not null)
            return fullPath;

        throw new InvalidDataException($"Session '{sessionDir}' does not contain a continuous primary video.");
    }

    private static ExportFileSpec BuildFileSpec(string sessionDir, string fullPath, string primaryVideoRelativePath)
    {
        string sessionRelativePath = Path.GetRelativePath(sessionDir, fullPath);
        string normalizedRelativePath = SessionPackageValidator.NormalizeArchivePath(sessionRelativePath);
        string archivePath = SessionPackageValidator.GetArchiveSessionPath(normalizedRelativePath);
        bool required = string.Equals(normalizedRelativePath, SessionStoragePaths.SessionMetadataFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedRelativePath, SessionPackageValidator.NormalizeArchivePath(primaryVideoRelativePath), StringComparison.OrdinalIgnoreCase);

        return new ExportFileSpec(
            FullPath: fullPath,
            ArchivePath: archivePath,
            SizeBytes: new FileInfo(fullPath).Length,
            Sha256: SessionPackageValidator.ComputeSha256Hex(fullPath),
            Required: required);
    }

    private static IReadOnlyList<SessionPackageOmittedAsset> FindOmittedExternalAssets(string sessionDir)
    {
        string settingsPath = SessionProjectSettingsDocument.GetPath(sessionDir);
        if (!File.Exists(settingsPath))
            return Array.Empty<SessionPackageOmittedAsset>();

        SessionProjectSettingsDocument document;
        try
        {
            document = SessionProjectSettingsDocument.Load(settingsPath);
        }
        catch
        {
            return Array.Empty<SessionPackageOmittedAsset>();
        }

        return EnumerateExternalAssetSettings(sessionDir, document.InitialExportSettings)
            .Select(asset => new SessionPackageOmittedAsset
            {
                SettingName = asset.SettingName,
                OriginalPath = asset.OriginalPath,
            })
            .ToArray();
    }

    private static IEnumerable<(string SettingName, string OriginalPath)> EnumerateExternalAssetSettings(
        string sessionDir,
        ExportSettings settings)
    {
        foreach ((string settingName, string? pathValue) in new[]
        {
            (nameof(ExportSettings.BackgroundImagePath), settings.BackgroundImagePath),
            (nameof(ExportSettings.CustomCursorImagePath), settings.CustomCursorImagePath),
            (nameof(ExportSettings.BackgroundMusicPath), settings.BackgroundMusicPath),
        })
        {
            if (string.IsNullOrWhiteSpace(pathValue))
                continue;

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(pathValue);
            }
            catch
            {
                continue;
            }

            if (!IsWithinDirectory(fullPath, sessionDir))
                yield return (settingName, pathValue);
        }
    }

    private static bool IsWithinDirectory(string candidatePath, string rootDirectory)
    {
        string normalizedCandidate = Path.GetFullPath(candidatePath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string normalizedRoot = Path.GetFullPath(rootDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        return normalizedCandidate.StartsWith(
            normalizedRoot + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedCandidate, normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static string? GetAppVersion()
        => Assembly.GetEntryAssembly()?.GetName().Version?.ToString()
            ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString();

    private sealed record ExportFileSpec(
        string FullPath,
        string ArchivePath,
        long SizeBytes,
        string Sha256,
        bool Required);
}

public sealed record SessionPackageExportResult(
    string PackagePath,
    SessionPackageManifest Manifest);
