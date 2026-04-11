namespace ScreenStudio.Core.Editing;

public sealed record CompiledTimelineSegment(
    double SourceStartMs,
    double SourceEndMs,
    double SpeedFactor,
    double EditedStartMs,
    double EditedEndMs,
    double EditedDurationMs);

public sealed class CompiledTimeline
{
    public CompiledTimeline(IReadOnlyList<CompiledTimelineSegment> segments, double sourceDurationMs, double editedDurationMs)
    {
        Segments = segments;
        SourceDurationMs = sourceDurationMs;
        EditedDurationMs = editedDurationMs;
    }

    public IReadOnlyList<CompiledTimelineSegment> Segments { get; }

    public double SourceDurationMs { get; }

    public double EditedDurationMs { get; }
}
