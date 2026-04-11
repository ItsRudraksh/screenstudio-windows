namespace ScreenStudio.Core.Editing;

public static class TimelineValidator
{
    private const double MinSpeed = 0.5;
    private const double MaxSpeed = 2.0;
    private const double Epsilon = 0.0001;

    public static CompiledTimeline Compile(TimelineEditDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.SchemaVersion <= 0)
            throw new InvalidDataException("timeline_edits.json has an invalid schemaVersion.");

        if (document.SourceDurationMs <= 0)
            throw new InvalidDataException("timeline_edits.json must have a positive sourceDurationMs.");

        if (document.Segments is null || document.Segments.Count == 0)
            throw new InvalidDataException("timeline_edits.json must contain at least one segment.");

        var normalized = new List<TimelineSegment>();
        double? previousEndMs = null;

        foreach (var segment in document.Segments.OrderBy(s => s.SourceStartMs))
        {
            if (segment.SourceEndMs - segment.SourceStartMs <= Epsilon)
                throw new InvalidDataException("timeline_edits.json contains a zero-length segment.");

            if (segment.SourceStartMs < -Epsilon || segment.SourceEndMs > document.SourceDurationMs + Epsilon)
                throw new InvalidDataException("timeline_edits.json contains a segment outside sourceDurationMs.");

            if (segment.SpeedFactor < MinSpeed - Epsilon || segment.SpeedFactor > MaxSpeed + Epsilon)
                throw new InvalidDataException("timeline_edits.json contains an out-of-range speedFactor.");

            if (previousEndMs.HasValue && segment.SourceStartMs < previousEndMs.Value - Epsilon)
                throw new InvalidDataException("timeline_edits.json contains overlapping source segments.");

            var clamped = new TimelineSegment
            {
                SourceStartMs = Clamp(segment.SourceStartMs, 0, document.SourceDurationMs),
                SourceEndMs = Clamp(segment.SourceEndMs, 0, document.SourceDurationMs),
                SpeedFactor = segment.SpeedFactor,
            };

            if (normalized.Count > 0)
            {
                var last = normalized[^1];
                bool contiguous = Math.Abs(last.SourceEndMs - clamped.SourceStartMs) <= Epsilon;
                bool sameSpeed = Math.Abs(last.SpeedFactor - clamped.SpeedFactor) <= Epsilon;
                if (contiguous && sameSpeed)
                {
                    normalized[^1] = new TimelineSegment
                    {
                        SourceStartMs = last.SourceStartMs,
                        SourceEndMs = clamped.SourceEndMs,
                        SpeedFactor = last.SpeedFactor,
                    };
                }
                else
                {
                    normalized.Add(clamped);
                }
            }
            else
            {
                normalized.Add(clamped);
            }

            previousEndMs = clamped.SourceEndMs;
        }

        var compiled = new List<CompiledTimelineSegment>(normalized.Count);
        double editedCursorMs = 0;

        foreach (var segment in normalized)
        {
            double sourceDurationMs = segment.SourceEndMs - segment.SourceStartMs;
            double editedDurationMs = sourceDurationMs / segment.SpeedFactor;
            if (editedDurationMs <= Epsilon)
                throw new InvalidDataException("timeline_edits.json produced a zero-length edited segment.");

            double editedEndMs = editedCursorMs + editedDurationMs;
            compiled.Add(new CompiledTimelineSegment(
                segment.SourceStartMs,
                segment.SourceEndMs,
                segment.SpeedFactor,
                editedCursorMs,
                editedEndMs,
                editedDurationMs));
            editedCursorMs = editedEndMs;
        }

        if (editedCursorMs <= Epsilon)
            throw new InvalidDataException("timeline_edits.json produced an empty edited timeline.");

        return new CompiledTimeline(compiled, document.SourceDurationMs, editedCursorMs);
    }

    public static TimelineEditDocument Normalize(TimelineEditDocument document)
    {
        var compiled = Compile(document);
        return new TimelineEditDocument
        {
            SchemaVersion = document.SchemaVersion,
            SourceDurationMs = document.SourceDurationMs,
            Segments = compiled.Segments
                .Select(segment => new TimelineSegment
                {
                    SourceStartMs = segment.SourceStartMs,
                    SourceEndMs = segment.SourceEndMs,
                    SpeedFactor = segment.SpeedFactor,
                })
                .ToList(),
        };
    }

    private static double Clamp(double value, double min, double max) => Math.Min(max, Math.Max(min, value));
}
