namespace ScreenStudio.Core.Editing;

public sealed class TimelineMapper
{
    private const double Epsilon = 0.0001;

    public TimelineMapper(CompiledTimeline timeline)
    {
        Timeline = timeline ?? throw new ArgumentNullException(nameof(timeline));
    }

    public CompiledTimeline Timeline { get; }

    public double EditedDurationMs => Timeline.EditedDurationMs;

    public double MapEditedToSource(double editedMs)
    {
        if (Timeline.Segments.Count == 0)
            throw new InvalidOperationException("Timeline has no segments.");

        if (editedMs <= 0)
        {
            var first = Timeline.Segments[0];
            return first.SourceStartMs;
        }

        if (editedMs >= EditedDurationMs)
        {
            var last = Timeline.Segments[^1];
            return last.SourceEndMs;
        }

        foreach (var segment in Timeline.Segments)
        {
            bool inSegment = editedMs >= segment.EditedStartMs - Epsilon
                && editedMs < segment.EditedEndMs - Epsilon;
            if (!inSegment)
                continue;

            return segment.SourceStartMs
                + (editedMs - segment.EditedStartMs) * segment.SpeedFactor;
        }

        var tail = Timeline.Segments[^1];
        return tail.SourceEndMs;
    }

    public double MapSourceToEdited(double sourceMs)
    {
        if (Timeline.Segments.Count == 0)
            throw new InvalidOperationException("Timeline has no segments.");

        if (sourceMs <= Timeline.Segments[0].SourceStartMs)
            return 0;

        foreach (var segment in Timeline.Segments)
        {
            if (sourceMs < segment.SourceStartMs)
                return segment.EditedStartMs;

            bool inSegment = sourceMs >= segment.SourceStartMs - Epsilon
                && sourceMs < segment.SourceEndMs - Epsilon;
            if (!inSegment)
                continue;

            return segment.EditedStartMs
                + (sourceMs - segment.SourceStartMs) / segment.SpeedFactor;
        }

        return EditedDurationMs;
    }

    public bool TryMapSourceToEdited(double sourceMs, out double editedMs)
    {
        if (Timeline.Segments.Count == 0)
            throw new InvalidOperationException("Timeline has no segments.");

        foreach (var segment in Timeline.Segments)
        {
            bool inSegment = sourceMs >= segment.SourceStartMs - Epsilon
                && sourceMs < segment.SourceEndMs - Epsilon;
            if (!inSegment)
                continue;

            editedMs = segment.EditedStartMs
                + (sourceMs - segment.SourceStartMs) / segment.SpeedFactor;
            return true;
        }

        var last = Timeline.Segments[^1];
        if (Math.Abs(sourceMs - last.SourceEndMs) <= Epsilon)
        {
            editedMs = EditedDurationMs;
            return true;
        }

        editedMs = 0;
        return false;
    }
}
