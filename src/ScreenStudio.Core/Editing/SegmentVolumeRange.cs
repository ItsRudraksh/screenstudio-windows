namespace ScreenStudio.Core.Editing;

public sealed class SegmentVolumeRange
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public bool Enabled { get; init; } = true;

    public double EditedStartMs { get; init; }

    public double EditedEndMs { get; init; }

    public double Gain { get; init; } = 1.0;
}
