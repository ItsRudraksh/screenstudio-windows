using System.Text.Json;

namespace ScreenStudio.Core.AppState;

public sealed class GlobalHotkeySettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string _settingsPath;

    public GlobalHotkeySettingsStore(string settingsPath)
    {
        if (string.IsNullOrWhiteSpace(settingsPath))
            throw new ArgumentException("Settings path is required.", nameof(settingsPath));

        _settingsPath = settingsPath;
    }

    public string SettingsPath => _settingsPath;

    public static GlobalHotkeySettingsStore CreateDefault() => new(
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ScreenStudio",
            "global_hotkey_settings.json"));

    public GlobalHotkeySettings Load()
    {
        if (!File.Exists(_settingsPath))
            throw new FileNotFoundException("Global hotkey settings file was not found.", _settingsPath);

        using var stream = File.OpenRead(_settingsPath);
        var settings = JsonSerializer.Deserialize<GlobalHotkeySettings>(stream, JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize global hotkey settings.");

        return GlobalHotkeySettings.Validate(settings);
    }

    public GlobalHotkeySettings LoadOrDefault()
    {
        try
        {
            return Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return GlobalHotkeySettings.CreateDefault();
        }
    }

    public void Save(GlobalHotkeySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string fullPath = Path.GetFullPath(_settingsPath);
        string? directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidDataException("Global hotkey settings path is invalid.");

        Directory.CreateDirectory(directory);

        string tempPath = $"{fullPath}.tmp";
        string json = JsonSerializer.Serialize(GlobalHotkeySettings.Validate(settings), JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, fullPath, overwrite: true);
    }
}
