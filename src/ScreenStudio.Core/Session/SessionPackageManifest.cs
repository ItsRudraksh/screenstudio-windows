using System.Text.Json;

namespace ScreenStudio.Core.Session;

public sealed class SessionPackageManifest
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public const string CurrentSchema = "screenstudio.session-package";
    public const int CurrentMajorVersion = 1;
    public const int CurrentMinorVersion = 0;

    public string Schema { get; init; } = CurrentSchema;

    public SessionPackageVersion Version { get; init; } = new();

    public string PackageId { get; init; } = Guid.NewGuid().ToString("N");

    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;

    public string SessionRoot { get; init; } = SessionStoragePaths.SessionPackageSessionRootFolderName;

    public string SessionId { get; init; } = string.Empty;

    public string? ExportedWithAppVersion { get; init; }

    public IReadOnlyList<SessionPackageFileEntry> Files { get; init; } = Array.Empty<SessionPackageFileEntry>();

    public IReadOnlyList<SessionPackageOmittedAsset> OmittedExternalAssets { get; init; } = Array.Empty<SessionPackageOmittedAsset>();

    public static SessionPackageManifest Load(string path)
    {
        var manifest = JsonSerializer.Deserialize<SessionPackageManifest>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize session package manifest.");

        return Validate(manifest);
    }

    public static SessionPackageManifest FromJson(string json)
    {
        var manifest = JsonSerializer.Deserialize<SessionPackageManifest>(json, JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize session package manifest.");

        return Validate(manifest);
    }

    public string ToJson()
        => JsonSerializer.Serialize(Validate(this), JsonOptions);

    public static SessionPackageManifest Validate(SessionPackageManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        if (!string.Equals(manifest.Schema, CurrentSchema, StringComparison.Ordinal))
            throw new InvalidDataException($"Unsupported session package schema '{manifest.Schema}'.");

        if (manifest.Version.Major <= 0)
            throw new InvalidDataException("Session package version is required.");

        if (manifest.Version.Major > CurrentMajorVersion)
            throw new InvalidDataException(
                $"Session package version '{manifest.Version.Major}.{manifest.Version.Minor}' is newer than this app supports.");

        if (string.IsNullOrWhiteSpace(manifest.PackageId))
            throw new InvalidDataException("Session package id is required.");

        if (string.IsNullOrWhiteSpace(manifest.SessionRoot))
            throw new InvalidDataException("Session package sessionRoot is required.");

        if (!string.Equals(manifest.SessionRoot, SessionStoragePaths.SessionPackageSessionRootFolderName, StringComparison.Ordinal))
            throw new InvalidDataException($"Unsupported session package sessionRoot '{manifest.SessionRoot}'.");

        if (string.IsNullOrWhiteSpace(manifest.SessionId))
            throw new InvalidDataException("Session package sessionId is required.");

        var files = (manifest.Files ?? Array.Empty<SessionPackageFileEntry>())
            .Select(SessionPackageFileEntry.Validate)
            .ToArray();

        if (files.Length == 0)
            throw new InvalidDataException("Session package must contain at least one file entry.");

        var omittedAssets = (manifest.OmittedExternalAssets ?? Array.Empty<SessionPackageOmittedAsset>())
            .Select(SessionPackageOmittedAsset.Validate)
            .ToArray();

        return new SessionPackageManifest
        {
            Schema = manifest.Schema,
            Version = SessionPackageVersion.Validate(manifest.Version),
            PackageId = manifest.PackageId.Trim(),
            CreatedUtc = manifest.CreatedUtc == default ? DateTime.UtcNow : manifest.CreatedUtc,
            SessionRoot = manifest.SessionRoot.Trim(),
            SessionId = manifest.SessionId.Trim(),
            ExportedWithAppVersion = string.IsNullOrWhiteSpace(manifest.ExportedWithAppVersion)
                ? null
                : manifest.ExportedWithAppVersion.Trim(),
            Files = files,
            OmittedExternalAssets = omittedAssets,
        };
    }
}

public sealed class SessionPackageVersion
{
    public int Major { get; init; } = SessionPackageManifest.CurrentMajorVersion;

    public int Minor { get; init; } = SessionPackageManifest.CurrentMinorVersion;

    public static SessionPackageVersion Validate(SessionPackageVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);

        if (version.Major <= 0)
            throw new InvalidDataException("Session package major version must be positive.");

        if (version.Minor < 0)
            throw new InvalidDataException("Session package minor version cannot be negative.");

        return new SessionPackageVersion
        {
            Major = version.Major,
            Minor = version.Minor,
        };
    }
}

public sealed class SessionPackageFileEntry
{
    public string Path { get; init; } = string.Empty;

    public long SizeBytes { get; init; }

    public string Sha256 { get; init; } = string.Empty;

    public bool Required { get; init; }

    public static SessionPackageFileEntry Validate(SessionPackageFileEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (string.IsNullOrWhiteSpace(entry.Path))
            throw new InvalidDataException("Session package file path is required.");

        if (entry.SizeBytes < 0)
            throw new InvalidDataException($"Session package file '{entry.Path}' has an invalid size.");

        if (string.IsNullOrWhiteSpace(entry.Sha256))
            throw new InvalidDataException($"Session package file '{entry.Path}' is missing sha256.");

        return new SessionPackageFileEntry
        {
            Path = entry.Path.Trim(),
            SizeBytes = entry.SizeBytes,
            Sha256 = entry.Sha256.Trim(),
            Required = entry.Required,
        };
    }
}

public sealed class SessionPackageOmittedAsset
{
    public string SettingName { get; init; } = string.Empty;

    public string OriginalPath { get; init; } = string.Empty;

    public static SessionPackageOmittedAsset Validate(SessionPackageOmittedAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);

        if (string.IsNullOrWhiteSpace(asset.SettingName))
            throw new InvalidDataException("Session package omitted asset settingName is required.");

        if (string.IsNullOrWhiteSpace(asset.OriginalPath))
            throw new InvalidDataException($"Session package omitted asset '{asset.SettingName}' originalPath is required.");

        return new SessionPackageOmittedAsset
        {
            SettingName = asset.SettingName.Trim(),
            OriginalPath = asset.OriginalPath.Trim(),
        };
    }
}
