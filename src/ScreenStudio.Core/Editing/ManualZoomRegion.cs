namespace ScreenStudio.Core.Editing;

public sealed class ManualZoomRegion
{
    public string Id { get; init; } = string.Empty;

    public bool Enabled { get; init; } = true;

    public double EditedStartMs { get; init; }

    public double EditedEndMs { get; init; }

    // Normalized source-space region (0.0 - 1.0).
    public float Left { get; init; } = 0.25f;
    public float Top { get; init; } = 0.25f;
    public float Width { get; init; } = 0.5f;
    public float Height { get; init; } = 0.5f;

    // Optional override; otherwise ExportSettings.ZoomLevel is used.
    public float? ZoomLevelOverride { get; init; }
}
