using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Presets;

public sealed class ExportPresetDocument
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public required string PresetId { get; init; }

    public required string Name { get; init; }

    public DateTime CreatedUtc { get; init; }

    public DateTime UpdatedUtc { get; init; }

    public required ExportSettings Settings { get; init; }

    public ExportPresetSummary ToSummary() => new(PresetId, Name, CreatedUtc, UpdatedUtc);

    public ExportPresetDocument Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        PresetId = PresetId,
        Name = Name,
        CreatedUtc = CreatedUtc,
        UpdatedUtc = UpdatedUtc,
        Settings = Settings.Clone(),
    };

    public static ExportSettings NormalizeSettingsForStorage(ExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var normalized = settings.Clone();
        normalized.PlatformExportPreset = PlatformExportPreset.Custom;
        return normalized;
    }
}

public sealed record ExportPresetSummary(
    string PresetId,
    string Name,
    DateTime CreatedUtc,
    DateTime UpdatedUtc);

public sealed record ExportPresetListResult(
    IReadOnlyList<ExportPresetSummary> Presets,
    IReadOnlyList<string> Warnings);
