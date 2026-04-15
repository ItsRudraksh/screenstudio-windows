using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public sealed class RecordingLifecycleMarkerStoreTests
{
    [Fact]
    public void SaveLoadDelete_RoundTripsMarker()
    {
        using var temp = new TemporaryDirectory();
        string sessionDir = Path.Combine(temp.Path, "2026-04-14_12-00-00");
        Directory.CreateDirectory(sessionDir);

        var store = new RecordingLifecycleMarkerStore();
        var marker = new RecordingLifecycleMarker
        {
            State = RecordingLifecycleState.Recording,
            UpdatedUtc = new DateTime(2026, 4, 14, 12, 0, 5, DateTimeKind.Utc),
            RecordingStartTimeUtc = new DateTime(2026, 4, 14, 12, 0, 0, DateTimeKind.Utc),
        };

        store.Save(sessionDir, marker);

        Assert.True(store.Exists(sessionDir));

        RecordingLifecycleMarker loaded = store.Load(sessionDir);
        Assert.Equal(RecordingLifecycleMarker.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal(marker.State, loaded.State);
        Assert.Equal(marker.UpdatedUtc, loaded.UpdatedUtc);
        Assert.Equal(marker.RecordingStartTimeUtc, loaded.RecordingStartTimeUtc);

        store.Delete(sessionDir);

        Assert.False(store.Exists(sessionDir));
        Assert.Null(store.TryLoad(sessionDir));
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
