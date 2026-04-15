using System.Text.Json;

namespace ScreenStudio.Core.Session;

public sealed class RecordingLifecycleMarkerStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static string GetPath(string sessionDir)
        => SessionStoragePaths.GetRecordingLifecyclePath(sessionDir);

    public bool Exists(string sessionDir)
        => File.Exists(GetPath(sessionDir));

    public RecordingLifecycleMarker Load(string sessionDir)
    {
        string path = GetPath(sessionDir);
        return JsonSerializer.Deserialize<RecordingLifecycleMarker>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize recording lifecycle marker.");
    }

    public RecordingLifecycleMarker? TryLoad(string sessionDir)
    {
        string path = GetPath(sessionDir);
        if (!File.Exists(path))
            return null;

        return Load(sessionDir);
    }

    public void Save(string sessionDir, RecordingLifecycleMarker marker)
    {
        string path = GetPath(sessionDir);
        File.WriteAllText(path, JsonSerializer.Serialize(marker, JsonOptions));
    }

    public void Delete(string sessionDir)
    {
        string path = GetPath(sessionDir);
        if (File.Exists(path))
            File.Delete(path);
    }
}
