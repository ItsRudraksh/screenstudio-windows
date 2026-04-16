using System.Text.Json;

namespace ScreenStudio.Core.Session;

public sealed class SessionCapabilitiesDocument
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public SessionMediaCapabilityFlags Media { get; init; } = new();

    public static string GetPath(string sessionDir)
        => Path.Combine(sessionDir, SessionStoragePaths.SessionCapabilitiesFileName);

    public static SessionCapabilitiesDocument Load(string path)
    {
        var document = JsonSerializer.Deserialize<SessionCapabilitiesDocument>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize session_capabilities.json.");

        return Validate(document);
    }

    public void Save(string sessionDir)
    {
        string path = GetPath(sessionDir);
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidDataException("Session capabilities path is invalid.");

        Directory.CreateDirectory(directory);

        string tempPath = $"{fullPath}.tmp";
        string json = JsonSerializer.Serialize(Validate(this), JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, fullPath, overwrite: true);
    }

    private static SessionCapabilitiesDocument Validate(SessionCapabilitiesDocument document)
    {
        if (document.SchemaVersion <= 0 || document.SchemaVersion > CurrentSchemaVersion)
            throw new InvalidDataException($"Unsupported session capabilities schema version '{document.SchemaVersion}'.");

        return new SessionCapabilitiesDocument
        {
            SchemaVersion = document.SchemaVersion,
            Media = document.Media ?? new SessionMediaCapabilityFlags(),
        };
    }
}

public sealed class SessionMediaCapabilityFlags
{
    public bool UsesMediaSourceManifest { get; init; }

    public bool HasRecordedMedia { get; init; }

    public bool HasImportedMedia { get; init; }

    public bool HasSegmentedMedia { get; init; }
}
