namespace ScreenStudio.Core.Session;

public sealed class RecordingLifecycleMarker
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public required RecordingLifecycleState State { get; init; }
    public required DateTime UpdatedUtc { get; init; }
    public DateTime? RecordingStartTimeUtc { get; init; }
}
