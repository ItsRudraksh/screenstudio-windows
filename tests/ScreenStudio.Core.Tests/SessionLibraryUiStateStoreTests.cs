using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public sealed class SessionLibraryUiStateStoreTests
{
    [Fact]
    public void SaveAndLoad_RoundTripsLastSelectedSessionDirectory()
    {
        using var temp = new TemporaryDirectory();
        string statePath = Path.Combine(temp.Path, "session_library_state.json");
        var store = new SessionLibraryUiStateStore(statePath);
        var state = new SessionLibraryUiState
        {
            LastSelectedSessionDir = @"C:\Users\tester\Videos\ScreenStudio\2026-04-14_12-00-00",
        };

        store.Save(state);
        SessionLibraryUiState loaded = store.Load();

        Assert.Equal(state.LastSelectedSessionDir, loaded.LastSelectedSessionDir);
        Assert.Equal(SessionLibraryUiState.CurrentSchemaVersion, loaded.SchemaVersion);
    }

    [Fact]
    public void LoadOrDefault_ReturnsDefault_WhenStateFileIsMissing()
    {
        using var temp = new TemporaryDirectory();
        var store = new SessionLibraryUiStateStore(Path.Combine(temp.Path, "missing.json"));

        SessionLibraryUiState loaded = store.LoadOrDefault();

        Assert.Null(loaded.LastSelectedSessionDir);
        Assert.Equal(SessionLibraryUiState.CurrentSchemaVersion, loaded.SchemaVersion);
    }

    [Fact]
    public void LoadOrDefault_ReturnsDefault_WhenStateFileIsCorrupt()
    {
        using var temp = new TemporaryDirectory();
        string statePath = Path.Combine(temp.Path, "session_library_state.json");
        File.WriteAllText(statePath, "{ not valid json");
        var store = new SessionLibraryUiStateStore(statePath);

        SessionLibraryUiState loaded = store.LoadOrDefault();

        Assert.Null(loaded.LastSelectedSessionDir);
        Assert.Equal(SessionLibraryUiState.CurrentSchemaVersion, loaded.SchemaVersion);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "ScreenStudio.Core.Tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
    }
}
