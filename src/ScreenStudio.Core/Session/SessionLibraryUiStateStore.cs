using System.Text.Json;

namespace ScreenStudio.Core.Session;

public sealed class SessionLibraryUiStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string _statePath;

    public SessionLibraryUiStateStore(string statePath)
    {
        if (string.IsNullOrWhiteSpace(statePath))
            throw new ArgumentException("State path is required.", nameof(statePath));

        _statePath = statePath;
    }

    public static SessionLibraryUiStateStore CreateDefault() => new(
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ScreenStudio",
            "session_library_state.json"));

    public SessionLibraryUiState Load()
    {
        if (!File.Exists(_statePath))
            throw new FileNotFoundException("Session library state file was not found.", _statePath);

        using var stream = File.OpenRead(_statePath);
        var state = JsonSerializer.Deserialize<SessionLibraryUiState>(stream, JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize session library state.");

        return SessionLibraryUiState.Validate(state);
    }

    public SessionLibraryUiState LoadOrDefault()
    {
        try
        {
            return Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return new SessionLibraryUiState();
        }
    }

    public void Save(SessionLibraryUiState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        string fullPath = Path.GetFullPath(_statePath);
        string? directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidDataException("Session library state path is invalid.");

        Directory.CreateDirectory(directory);

        var normalized = SessionLibraryUiState.Validate(state);
        string tempPath = $"{fullPath}.tmp";
        string json = JsonSerializer.Serialize(normalized, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, fullPath, overwrite: true);
    }
}
