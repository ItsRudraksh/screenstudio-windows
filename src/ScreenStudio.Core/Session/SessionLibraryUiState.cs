namespace ScreenStudio.Core.Session;

public sealed class SessionLibraryUiState
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public string? LastSelectedSessionDir { get; init; }

    public static SessionLibraryUiState Validate(SessionLibraryUiState state)
    {
        if (state.SchemaVersion <= 0 || state.SchemaVersion > CurrentSchemaVersion)
            throw new InvalidDataException($"Unsupported session library UI state schema version '{state.SchemaVersion}'.");

        return new SessionLibraryUiState
        {
            SchemaVersion = state.SchemaVersion,
            LastSelectedSessionDir = string.IsNullOrWhiteSpace(state.LastSelectedSessionDir)
                ? null
                : state.LastSelectedSessionDir,
        };
    }
}
