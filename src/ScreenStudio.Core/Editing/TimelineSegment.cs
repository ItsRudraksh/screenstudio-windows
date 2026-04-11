namespace ScreenStudio.Core.Editing;

public sealed class TimelineSegment
{
    public double SourceStartMs { get; init; }
    public double SourceEndMs { get; init; }
    public double SpeedFactor { get; init; } = 1.0;
}
