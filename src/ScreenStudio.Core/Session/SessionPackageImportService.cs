using System.IO.Compression;

namespace ScreenStudio.Core.Session;

public sealed class SessionPackageImportService
{
    private readonly string _sessionRoot;
    private readonly SessionPackageValidator _validator;

    public SessionPackageImportService(
        string sessionRoot,
        SessionPackageValidator? validator = null)
    {
        if (string.IsNullOrWhiteSpace(sessionRoot))
            throw new ArgumentException("Session root is required.", nameof(sessionRoot));

        _sessionRoot = sessionRoot;
        _validator = validator ?? new SessionPackageValidator();
    }

    public static SessionPackageImportService CreateDefault()
        => new(SessionStoragePaths.GetDefaultSessionRoot());

    public string SessionRoot => _sessionRoot;

    public SessionPackageImportResult Import(string packagePath)
    {
        if (string.IsNullOrWhiteSpace(packagePath))
            throw new ArgumentException("Package path is required.", nameof(packagePath));

        string fullPackagePath = Path.GetFullPath(packagePath);
        if (!File.Exists(fullPackagePath))
            throw new FileNotFoundException("The selected package file does not exist.", fullPackagePath);

        using (File.Open(fullPackagePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
        }

        string stagingRoot = Path.Combine(
            SessionStoragePaths.GetPackageImportStagingRoot(),
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingRoot);

        try
        {
            SessionPackageValidationResult archiveValidation;
            using (FileStream fileStream = File.OpenRead(fullPackagePath))
            using (var archive = new ZipArchive(fileStream, ZipArchiveMode.Read, leaveOpen: false))
            {
                archiveValidation = _validator.ValidateArchive(archive);
                ExtractSessionEntries(archive, archiveValidation, stagingRoot);
            }

            string stagedSessionDir = Path.Combine(stagingRoot, SessionStoragePaths.SessionPackageSessionRootFolderName);
            SessionPackageStagedValidationResult stagedValidation = _validator.ValidateStagedSession(stagedSessionDir);

            Directory.CreateDirectory(_sessionRoot);
            string destinationSessionDir = AllocateUniqueSessionDirectory(archiveValidation.Manifest.SessionId);
            Directory.Move(stagedSessionDir, destinationSessionDir);

            return new SessionPackageImportResult(
                destinationSessionDir,
                archiveValidation.Manifest,
                stagedValidation.SessionEntry,
                archiveValidation.Manifest.OmittedExternalAssets);
        }
        catch
        {
            try
            {
                if (Directory.Exists(stagingRoot))
                    Directory.Delete(stagingRoot, recursive: true);
            }
            catch
            {
            }

            throw;
        }
        finally
        {
            try
            {
                if (Directory.Exists(stagingRoot))
                    Directory.Delete(stagingRoot, recursive: true);
            }
            catch
            {
            }
        }
    }

    private static void ExtractSessionEntries(
        ZipArchive archive,
        SessionPackageValidationResult validation,
        string stagingRoot)
    {
        foreach (string archivePath in validation.ManifestArchivePaths)
        {
            if (string.Equals(archivePath, SessionStoragePaths.SessionPackageManifestFileName, StringComparison.Ordinal))
                continue;

            ZipArchiveEntry entry = archive.Entries.Single(archiveEntry =>
                string.Equals(
                    SessionPackageValidator.NormalizeArchivePath(archiveEntry.FullName),
                    archivePath,
                    StringComparison.OrdinalIgnoreCase));

            string relativeArchivePath = archivePath;
            string destinationPath = Path.GetFullPath(Path.Combine(
                stagingRoot,
                relativeArchivePath.Replace('/', Path.DirectorySeparatorChar)));

            if (!destinationPath.StartsWith(
                    Path.GetFullPath(stagingRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Session package entry '{archivePath}' escapes the staging directory.");
            }

            string? directory = Path.GetDirectoryName(destinationPath);
            if (string.IsNullOrWhiteSpace(directory))
                throw new InvalidDataException($"Session package entry '{archivePath}' has an invalid destination path.");

            Directory.CreateDirectory(directory);
            using Stream source = entry.Open();
            using FileStream destination = new(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
            source.CopyTo(destination);
        }
    }

    private string AllocateUniqueSessionDirectory(string preferredSessionId)
    {
        string safeSessionId = string.IsNullOrWhiteSpace(preferredSessionId)
            ? DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss")
            : preferredSessionId.Trim();

        string candidate = Path.Combine(_sessionRoot, safeSessionId);
        if (!Directory.Exists(candidate))
            return candidate;

        for (int suffix = 1; suffix < 1000; suffix++)
        {
            string copyCandidate = Path.Combine(_sessionRoot, $"{safeSessionId}_import-{suffix:D2}");
            if (!Directory.Exists(copyCandidate))
                return copyCandidate;
        }

        throw new IOException("Could not allocate a unique imported session directory.");
    }
}

public sealed record SessionPackageImportResult(
    string SessionDirectory,
    SessionPackageManifest Manifest,
    SessionLibraryEntry SessionEntry,
    IReadOnlyList<SessionPackageOmittedAsset> OmittedExternalAssets);
