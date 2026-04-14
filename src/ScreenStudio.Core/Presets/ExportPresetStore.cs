using System.Text.Json;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Presets;

public sealed class ExportPresetStore
{
    private sealed record ValidatedPreset(ExportPresetDocument Document, IReadOnlyList<string> Warnings);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string _presetDirectory;

    public ExportPresetStore(string presetDirectory)
    {
        if (string.IsNullOrWhiteSpace(presetDirectory))
            throw new ArgumentException("Preset directory is required.", nameof(presetDirectory));

        _presetDirectory = presetDirectory;
    }

    public string PresetDirectory => _presetDirectory;

    public static ExportPresetStore CreateDefault() => new(
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ScreenStudio",
            "ExportPresets"));

    public ExportPresetListResult List()
    {
        if (!Directory.Exists(_presetDirectory))
            return new ExportPresetListResult(Array.Empty<ExportPresetSummary>(), Array.Empty<string>());

        var presets = new List<ExportPresetSummary>();
        var warnings = new List<string>();

        foreach (string path in Directory.EnumerateFiles(_presetDirectory, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                presets.Add(ReadDocument(path).ToSummary());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                warnings.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }

        return new ExportPresetListResult(
            presets
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.UpdatedUtc)
                .ToArray(),
            warnings);
    }

    public ExportPresetDocument Load(string presetId)
    {
        string path = GetPresetPath(presetId);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Preset '{presetId}' was not found.", path);

        return ReadDocument(path).Clone();
    }

    public ExportPresetDocument Create(string name, ExportSettings settings)
    {
        string normalizedName = NormalizeName(name);
        EnsureUniqueName(normalizedName);
        var normalizedSettings = ExportPresetDocument.NormalizeSettingsForStorageWithWarnings(settings);

        string presetId = Guid.NewGuid().ToString("N");
        DateTime now = DateTime.UtcNow;
        var document = new ExportPresetDocument
        {
            PresetId = presetId,
            Name = normalizedName,
            CreatedUtc = now,
            UpdatedUtc = now,
            Settings = normalizedSettings.Settings,
        };

        WriteDocument(document);
        return document.Clone();
    }

    public ExportPresetDocument Update(string presetId, ExportSettings settings)
    {
        var existing = Load(presetId);
        var normalizedSettings = ExportPresetDocument.NormalizeSettingsForStorageWithWarnings(settings);
        var updated = new ExportPresetDocument
        {
            SchemaVersion = existing.SchemaVersion,
            PresetId = existing.PresetId,
            Name = existing.Name,
            CreatedUtc = existing.CreatedUtc,
            UpdatedUtc = DateTime.UtcNow,
            Settings = normalizedSettings.Settings,
        };

        WriteDocument(updated);
        return updated.Clone();
    }

    public ExportPresetDocument ImportFromFile(string sourcePath)
        => ImportPreviewAsCopy(PreviewImportFromFile(sourcePath));

    public ExportPresetImportPreview PreviewImportFromFile(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new ArgumentException("Source path is required.", nameof(sourcePath));

        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("Preset import file was not found.", sourcePath);

        var imported = ReadDocumentWithWarnings(sourcePath);
        return new ExportPresetImportPreview(imported.Document.Clone(), imported.Warnings.ToArray());
    }

    public ExportPresetDocument ImportPreviewAsCopy(ExportPresetImportPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);

        string importedName = GetAvailableImportedName(preview.Document.Name);
        DateTime now = DateTime.UtcNow;
        var localDocument = new ExportPresetDocument
        {
            SchemaVersion = Math.Min(preview.Document.SchemaVersion, ExportPresetDocument.CurrentSchemaVersion),
            PresetId = Guid.NewGuid().ToString("N"),
            Name = importedName,
            CreatedUtc = now,
            UpdatedUtc = now,
            Settings = preview.Document.Settings.Clone(),
        };

        WriteDocument(localDocument);
        return localDocument.Clone();
    }

    public ExportPresetDocument ReplaceFromImportPreview(string presetId, ExportPresetImportPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);

        var existing = Load(presetId);
        var updated = new ExportPresetDocument
        {
            SchemaVersion = existing.SchemaVersion,
            PresetId = existing.PresetId,
            Name = existing.Name,
            CreatedUtc = existing.CreatedUtc,
            UpdatedUtc = DateTime.UtcNow,
            Settings = preview.Document.Settings.Clone(),
        };

        WriteDocument(updated);
        return updated.Clone();
    }

    public ExportPresetDocument ExportToFile(string presetId, string destinationPath)
    {
        if (string.IsNullOrWhiteSpace(destinationPath))
            throw new ArgumentException("Destination path is required.", nameof(destinationPath));

        var document = Load(presetId);
        WriteDocumentToPath(document, destinationPath);
        return document;
    }

    public void Delete(string presetId)
    {
        string path = GetPresetPath(presetId);
        if (File.Exists(path))
            File.Delete(path);
    }

    private ExportPresetDocument ReadDocument(string path)
        => ReadDocumentWithWarnings(path).Document;

    private ValidatedPreset ReadDocumentWithWarnings(string path)
    {
        using var stream = File.OpenRead(path);
        var document = JsonSerializer.Deserialize<ExportPresetDocument>(stream, JsonOptions)
            ?? throw new InvalidDataException($"Failed to deserialize preset '{Path.GetFileName(path)}'.");

        return Validate(document);
    }

    private void WriteDocument(ExportPresetDocument document)
    {
        Directory.CreateDirectory(_presetDirectory);

        WriteDocumentToPath(document, GetPresetPath(document.PresetId));
    }

    private ValidatedPreset Validate(ExportPresetDocument document)
    {
        if (document.SchemaVersion <= 0 || document.SchemaVersion > ExportPresetDocument.CurrentSchemaVersion)
            throw new InvalidDataException($"Unsupported preset schema version '{document.SchemaVersion}'.");

        if (string.IsNullOrWhiteSpace(document.PresetId))
            throw new InvalidDataException("Preset id is required.");

        if (string.IsNullOrWhiteSpace(document.Name))
            throw new InvalidDataException("Preset name is required.");

        if (document.Settings is null)
            throw new InvalidDataException("Preset settings are required.");

        var normalizedSettings = ExportPresetDocument.NormalizeSettingsForStorageWithWarnings(document.Settings);
        return new ValidatedPreset(new ExportPresetDocument
        {
            SchemaVersion = document.SchemaVersion,
            PresetId = document.PresetId,
            Name = document.Name.Trim(),
            CreatedUtc = document.CreatedUtc,
            UpdatedUtc = document.UpdatedUtc,
            Settings = normalizedSettings.Settings,
        }, normalizedSettings.Warnings);
    }

    private void EnsureUniqueName(string name)
    {
        var existing = List();
        if (existing.Presets.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"A preset named '{name}' already exists.");
    }

    private string GetAvailableImportedName(string baseName)
    {
        string normalizedBaseName = NormalizeName(baseName);
        if (!NameExists(normalizedBaseName))
            return normalizedBaseName;

        string importedName = $"{normalizedBaseName} (Imported)";
        if (!NameExists(importedName))
            return importedName;

        int suffix = 2;
        while (true)
        {
            string candidate = $"{normalizedBaseName} (Imported {suffix})";
            if (!NameExists(candidate))
                return candidate;

            suffix++;
        }
    }

    private bool NameExists(string name)
        => List().Presets.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    private static string NormalizeName(string name)
    {
        string normalized = name?.Trim() ?? string.Empty;
        if (normalized.Length == 0)
            throw new InvalidOperationException("Preset name cannot be empty.");

        return normalized;
    }

    private string GetPresetPath(string presetId)
    {
        string normalizedId = presetId?.Trim() ?? string.Empty;
        if (normalizedId.Length == 0 || normalizedId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("Preset id is invalid.");

        return Path.Combine(_presetDirectory, $"{normalizedId}.json");
    }

    private static void WriteDocumentToPath(ExportPresetDocument document, string path)
    {
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidDataException("Destination path is invalid.");

        Directory.CreateDirectory(directory);

        string tempPath = $"{fullPath}.tmp";
        string json = JsonSerializer.Serialize(document, JsonOptions);

        File.WriteAllText(tempPath, json);
        File.Move(tempPath, fullPath, overwrite: true);
    }
}
