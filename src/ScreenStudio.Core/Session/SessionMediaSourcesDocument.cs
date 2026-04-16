using System.Text.Json;

namespace ScreenStudio.Core.Session;

public sealed class SessionMediaSourcesDocument
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public IReadOnlyList<SessionMediaSource> Sources { get; init; } = Array.Empty<SessionMediaSource>();

    public static string GetPath(string sessionDir)
        => Path.Combine(sessionDir, SessionStoragePaths.MediaSourcesFileName);

    public static SessionMediaSourcesDocument Load(string path)
    {
        var document = JsonSerializer.Deserialize<SessionMediaSourcesDocument>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize media_sources.json.");

        return Validate(document);
    }

    public void Save(string sessionDir)
    {
        string path = GetPath(sessionDir);
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidDataException("Media sources path is invalid.");

        Directory.CreateDirectory(directory);

        string tempPath = $"{fullPath}.tmp";
        string json = JsonSerializer.Serialize(Validate(this), JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, fullPath, overwrite: true);
    }

    private static SessionMediaSourcesDocument Validate(SessionMediaSourcesDocument document)
    {
        if (document.SchemaVersion <= 0 || document.SchemaVersion > CurrentSchemaVersion)
            throw new InvalidDataException($"Unsupported media sources schema version '{document.SchemaVersion}'.");

        var sources = (document.Sources ?? Array.Empty<SessionMediaSource>())
            .Select(ValidateSource)
            .ToArray();

        return new SessionMediaSourcesDocument
        {
            SchemaVersion = document.SchemaVersion,
            Sources = sources,
        };
    }

    private static SessionMediaSource ValidateSource(SessionMediaSource source)
    {
        if (string.IsNullOrWhiteSpace(source.Id))
            throw new InvalidDataException("Media source id is required.");

        if (string.IsNullOrWhiteSpace(source.Role))
            throw new InvalidDataException($"Media source '{source.Id}' role is required.");

        if (string.IsNullOrWhiteSpace(source.Origin))
            throw new InvalidDataException($"Media source '{source.Id}' origin is required.");

        var segments = (source.Segments ?? Array.Empty<SessionMediaSegment>())
            .Select(segment => ValidateSegment(source.Id, segment))
            .ToArray();

        if (segments.Length == 0)
            throw new InvalidDataException($"Media source '{source.Id}' must contain at least one segment.");

        return new SessionMediaSource
        {
            Id = source.Id.Trim(),
            Role = source.Role.Trim(),
            Origin = source.Origin.Trim(),
            DisplayName = string.IsNullOrWhiteSpace(source.DisplayName) ? null : source.DisplayName.Trim(),
            Segments = segments,
        };
    }

    private static SessionMediaSegment ValidateSegment(string sourceId, SessionMediaSegment segment)
    {
        if (string.IsNullOrWhiteSpace(segment.RelativePath))
            throw new InvalidDataException($"Media source '{sourceId}' segment relativePath is required.");

        string normalizedPath = segment.RelativePath.Replace('/', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(normalizedPath))
            throw new InvalidDataException($"Media source '{sourceId}' segment path must be session-relative.");

        string[] parts = normalizedPath.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(part => part is "." or ".."))
            throw new InvalidDataException($"Media source '{sourceId}' segment path must stay within the session folder.");

        if (segment.StartMs < 0)
            throw new InvalidDataException($"Media source '{sourceId}' segment startMs cannot be negative.");

        return new SessionMediaSegment
        {
            RelativePath = string.Join(Path.DirectorySeparatorChar, parts),
            StartMs = segment.StartMs,
        };
    }
}

public sealed class SessionMediaSource
{
    public string Id { get; init; } = string.Empty;

    public string Role { get; init; } = string.Empty;

    public string Origin { get; init; } = string.Empty;

    public string? DisplayName { get; init; }

    public IReadOnlyList<SessionMediaSegment> Segments { get; init; } = Array.Empty<SessionMediaSegment>();
}

public sealed class SessionMediaSegment
{
    public string RelativePath { get; init; } = string.Empty;

    public double StartMs { get; init; }
}
