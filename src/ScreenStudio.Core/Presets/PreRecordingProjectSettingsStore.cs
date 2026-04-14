using System.Text.Json;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Presets;

public sealed class PreRecordingProjectSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string _settingsPath;

    public PreRecordingProjectSettingsStore(string settingsPath)
    {
        if (string.IsNullOrWhiteSpace(settingsPath))
            throw new ArgumentException("Settings path is required.", nameof(settingsPath));

        _settingsPath = settingsPath;
    }

    public string SettingsPath => _settingsPath;

    public static PreRecordingProjectSettingsStore CreateDefault() => new(
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ScreenStudio",
            "pre_record_project_settings.json"));

    public ExportSettings Load()
    {
        if (!File.Exists(_settingsPath))
            throw new FileNotFoundException("Pre-record settings file was not found.", _settingsPath);

        using var stream = File.OpenRead(_settingsPath);
        var settings = JsonSerializer.Deserialize<ExportSettings>(stream, JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize pre-record settings.");

        return settings.Clone();
    }

    public ExportSettings LoadOrDefault()
    {
        try
        {
            return Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return new ExportSettings();
        }
    }

    public void Save(ExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string fullPath = Path.GetFullPath(_settingsPath);
        string? directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidDataException("Pre-record settings path is invalid.");

        Directory.CreateDirectory(directory);

        string tempPath = $"{fullPath}.tmp";
        string json = JsonSerializer.Serialize(settings.Clone(), JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, fullPath, overwrite: true);
    }
}
