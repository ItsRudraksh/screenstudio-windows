using System.Text.Json;

namespace ScreenStudio.Core.Editing;

public sealed class ManualZoomDocument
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

    public List<ManualZoomRegion> Regions { get; init; } = [];

    public static string GetPath(string sessionDir) => Path.Combine(sessionDir, "manual_zoom_regions.json");

    public static ManualZoomDocument CreateDefault(double sourceDurationMs, double? editedDurationMs = null) => new()
    {
        SourceDurationMs = Math.Max(0, sourceDurationMs),
        EditedDurationMs = Math.Max(0, editedDurationMs ?? sourceDurationMs),
    };

    public static ManualZoomDocument LoadOrDefault(string sessionDir, double sourceDurationMs, double? editedDurationMs = null)
    {
        string path = GetPath(sessionDir);
        if (!File.Exists(path))
            return CreateDefault(sourceDurationMs, editedDurationMs);

        return Load(path);
    }

    public static ManualZoomDocument Load(string path)
    {
        var document = JsonSerializer.Deserialize<ManualZoomDocument>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize manual_zoom_regions.json.");

        return ManualZoomValidator.Normalize(document);
    }

    public void Save(string sessionDir)
    {
        string path = GetPath(sessionDir);
        var normalized = ManualZoomValidator.Normalize(this);
        File.WriteAllText(path, JsonSerializer.Serialize(normalized, JsonOptions));
    }
}
