namespace ScreenStudio.Core.Presets;

public sealed record ExportPresetImportPreview(
    ExportPresetDocument Document,
    IReadOnlyList<string> Warnings)
{
    public bool HasWarnings => Warnings.Count > 0;
}

public sealed record ExportPresetSettingsNormalizationResult(
    ScreenStudio.Core.Models.ExportSettings Settings,
    IReadOnlyList<string> Warnings);
