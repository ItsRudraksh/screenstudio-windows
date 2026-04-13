using System.Text.Json;

namespace ScreenStudio.Core.Editing;

public sealed class SegmentVolumeDocument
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

    public List<SegmentVolumeRange> Ranges { get; init; } = [];

    public static string GetPath(string sessionDir) => Path.Combine(sessionDir, "segment_volume_ranges.json");

    public static SegmentVolumeDocument CreateDefault(double sourceDurationMs, double? editedDurationMs = null) => new()
    {
        SourceDurationMs = Math.Max(0, sourceDurationMs),
        EditedDurationMs = Math.Max(0, editedDurationMs ?? sourceDurationMs),
    };

    public static SegmentVolumeDocument LoadOrDefault(string sessionDir, double sourceDurationMs, double? editedDurationMs = null)
    {
        string path = GetPath(sessionDir);
        if (!File.Exists(path))
            return CreateDefault(sourceDurationMs, editedDurationMs);

        return Load(path);
    }

    public static SegmentVolumeDocument Load(string path)
    {
        var document = JsonSerializer.Deserialize<SegmentVolumeDocument>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize segment_volume_ranges.json.");

        return SegmentVolumeValidator.Normalize(document);
    }

    public void Save(string sessionDir)
    {
        string path = GetPath(sessionDir);
        var normalized = SegmentVolumeValidator.Normalize(this);
        File.WriteAllText(path, JsonSerializer.Serialize(normalized, JsonOptions));
    }
}
