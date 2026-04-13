using System.Text.Json;

namespace ScreenStudio.Core.Editing;

public sealed class WebcamLayoutDocument
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public double SourceDurationMs { get; init; }

    public double EditedDurationMs { get; init; }

    public List<WebcamLayoutEvent> Events { get; init; } = [];

    public static string GetPath(string sessionDir) => Path.Combine(sessionDir, "webcam_layout_events.json");

    public static WebcamLayoutDocument CreateDefault(double sourceDurationMs, double? editedDurationMs = null) => new()
    {
        SourceDurationMs = Math.Max(0, sourceDurationMs),
        EditedDurationMs = Math.Max(0, editedDurationMs ?? sourceDurationMs),
    };

    public static WebcamLayoutDocument LoadOrDefault(string sessionDir, double sourceDurationMs, double? editedDurationMs = null)
    {
        string path = GetPath(sessionDir);
        if (!File.Exists(path))
            return CreateDefault(sourceDurationMs, editedDurationMs);

        return Load(path);
    }

    public static WebcamLayoutDocument Load(string path)
    {
        var document = JsonSerializer.Deserialize<WebcamLayoutDocument>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize webcam_layout_events.json.");

        return WebcamLayoutValidator.Normalize(document);
    }

    public void Save(string sessionDir)
    {
        string path = GetPath(sessionDir);
        var normalized = WebcamLayoutValidator.Normalize(this);
        File.WriteAllText(path, JsonSerializer.Serialize(normalized, JsonOptions));
    }
}
