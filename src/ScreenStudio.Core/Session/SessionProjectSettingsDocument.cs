using System.Text.Json;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Session;

public sealed class SessionProjectSettingsDocument
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public ExportSettings InitialExportSettings { get; init; } = new();

    public RecordingRegionContract? RecordingRegion { get; init; }

    public RecordingCaptureIntentContract? RecordingCaptureIntent { get; init; }

    public static string GetPath(string sessionDir) => Path.Combine(sessionDir, SessionStoragePaths.InitialExportSettingsFileName);

    public static SessionProjectSettingsDocument Load(string path)
    {
        var document = JsonSerializer.Deserialize<SessionProjectSettingsDocument>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize initial_export_settings.json.");

        return Validate(document);
    }

    public void Save(string sessionDir)
    {
        string path = GetPath(sessionDir);
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidDataException("Session settings path is invalid.");

        Directory.CreateDirectory(directory);

        var normalized = Validate(this);
        string tempPath = $"{fullPath}.tmp";
        string json = JsonSerializer.Serialize(normalized, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, fullPath, overwrite: true);
    }

    private static SessionProjectSettingsDocument Validate(SessionProjectSettingsDocument document)
    {
        if (document.SchemaVersion <= 0 || document.SchemaVersion > CurrentSchemaVersion)
            throw new InvalidDataException($"Unsupported session settings schema version '{document.SchemaVersion}'.");

        if (document.InitialExportSettings is null)
            throw new InvalidDataException("Initial export settings are required.");

        return new SessionProjectSettingsDocument
        {
            SchemaVersion = document.SchemaVersion,
            InitialExportSettings = document.InitialExportSettings.Clone(),
            RecordingRegion = ValidateRecordingRegion(document.RecordingRegion),
            RecordingCaptureIntent = ValidateRecordingCaptureIntent(document.RecordingCaptureIntent),
        };
    }

    private static RecordingRegionContract? ValidateRecordingRegion(RecordingRegionContract? region)
    {
        if (region is null)
            return null;

        region.Validate();
        return region.Clone();
    }

    private static RecordingCaptureIntentContract? ValidateRecordingCaptureIntent(RecordingCaptureIntentContract? intent)
    {
        if (intent is null)
            return null;

        intent.Validate();
        return intent.Clone();
    }
}
