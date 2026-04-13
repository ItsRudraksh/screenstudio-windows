using System.Text.Json;

namespace ScreenStudio.Core.Editing;

public sealed class CursorVisibilityDocument
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public double SourceDurationMs { get; init; }

    public double EditedDurationMs { get; init; }

    public List<CursorVisibilityRange> Ranges { get; init; } = [];

    public static string GetPath(string sessionDir) => Path.Combine(sessionDir, "cursor_visibility_ranges.json");

    public static CursorVisibilityDocument CreateDefault(double sourceDurationMs, double? editedDurationMs = null) => new()
    {
        SourceDurationMs = Math.Max(0, sourceDurationMs),
        EditedDurationMs = Math.Max(0, editedDurationMs ?? sourceDurationMs),
    };

    public static CursorVisibilityDocument LoadOrDefault(string sessionDir, double sourceDurationMs, double? editedDurationMs = null)
    {
        string path = GetPath(sessionDir);
        if (!File.Exists(path))
            return CreateDefault(sourceDurationMs, editedDurationMs);

        return Load(path);
    }

    public static CursorVisibilityDocument Load(string path)
    {
        var document = JsonSerializer.Deserialize<CursorVisibilityDocument>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize cursor_visibility_ranges.json.");

        return CursorVisibilityValidator.Normalize(document);
    }

    public void Save(string sessionDir)
    {
        string path = GetPath(sessionDir);
        var normalized = CursorVisibilityValidator.Normalize(this);
        File.WriteAllText(path, JsonSerializer.Serialize(normalized, JsonOptions));
    }
}
