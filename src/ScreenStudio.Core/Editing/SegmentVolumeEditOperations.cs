namespace ScreenStudio.Core.Editing;

public static class SegmentVolumeEditOperations
{
    private const double Epsilon = 0.0001;
    private const double MinimumRangeDurationMs = Epsilon * 2;

    public static SegmentVolumeDocument AddRange(SegmentVolumeDocument document, SegmentVolumeRange range)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(range);

        return Normalize(document, [.. document.Ranges, range]);
    }

    public static SegmentVolumeDocument SetRange(SegmentVolumeDocument document, string rangeId, double requestedStartMs, double requestedEndMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateRange(document, rangeId, (ranges, index, normalizedDocument) =>
        {
            SegmentVolumeRange current = ranges[index];
            double clampedStartMs = ClampStartForIndex(ranges, index, requestedStartMs, current.EditedEndMs);
            double clampedEndMs = ClampEndForIndex(ranges, index, requestedEndMs, clampedStartMs, normalizedDocument.EditedDurationMs);
            ranges[index] = CopyRange(current, editedStartMs: clampedStartMs, editedEndMs: clampedEndMs);
        });
    }

    public static SegmentVolumeDocument SetRangeStart(SegmentVolumeDocument document, string rangeId, double requestedStartMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateRange(document, rangeId, (ranges, index, _) =>
        {
            SegmentVolumeRange current = ranges[index];
            double clampedStartMs = ClampStartForIndex(ranges, index, requestedStartMs, current.EditedEndMs);
            ranges[index] = CopyRange(current, editedStartMs: clampedStartMs);
        });
    }

    public static SegmentVolumeDocument SetRangeEnd(SegmentVolumeDocument document, string rangeId, double requestedEndMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateRange(document, rangeId, (ranges, index, normalizedDocument) =>
        {
            SegmentVolumeRange current = ranges[index];
            double clampedEndMs = ClampEndForIndex(ranges, index, requestedEndMs, current.EditedStartMs, normalizedDocument.EditedDurationMs);
            ranges[index] = CopyRange(current, editedEndMs: clampedEndMs);
        });
    }

    public static SegmentVolumeDocument SetGain(SegmentVolumeDocument document, string rangeId, double requestedGain)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateRange(document, rangeId, (ranges, index, _) =>
        {
            SegmentVolumeRange current = ranges[index];
            double normalizedGain = double.IsFinite(requestedGain) ? Math.Clamp(requestedGain, 0.0, 2.0) : current.Gain;
            ranges[index] = CopyRange(current, gain: normalizedGain);
        });
    }

    public static SegmentVolumeDocument MoveRange(SegmentVolumeDocument document, string rangeId, double deltaMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateRange(document, rangeId, (ranges, index, normalizedDocument) =>
        {
            SegmentVolumeRange current = ranges[index];
            double widthMs = current.EditedEndMs - current.EditedStartMs;

            double minimumStartMs = GetPreviousEnabledEnd(ranges, index);
            double maximumStartMs = GetNextEnabledStart(ranges, index, normalizedDocument.EditedDurationMs) - widthMs;
            if (maximumStartMs < minimumStartMs)
                maximumStartMs = minimumStartMs;

            double requestedStartMs = current.EditedStartMs + deltaMs;
            double clampedStartMs = Math.Clamp(requestedStartMs, minimumStartMs, maximumStartMs);
            ranges[index] = CopyRange(current, editedStartMs: clampedStartMs, editedEndMs: clampedStartMs + widthMs);
        });
    }

    public static SegmentVolumeDocument DeleteRange(SegmentVolumeDocument document, string rangeId)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(rangeId);

        List<SegmentVolumeRange> ranges = document.Ranges
            .Where(range => !string.Equals(range.Id, rangeId, StringComparison.Ordinal))
            .ToList();

        return Normalize(document, ranges);
    }

    public static SegmentVolumeDocument ClearRanges(SegmentVolumeDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Normalize(document, []);
    }

    public static SegmentVolumeDocument RebaseEditedDuration(SegmentVolumeDocument document, double editedDurationMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        double normalizedEditedDurationMs = Math.Max(0, editedDurationMs);
        List<SegmentVolumeRange> retainedRanges = document.Ranges
            .Select(range =>
            {
                double clampedStartMs = Math.Min(range.EditedStartMs, normalizedEditedDurationMs);
                double clampedEndMs = Math.Min(range.EditedEndMs, normalizedEditedDurationMs);
                return CopyRange(range, editedStartMs: clampedStartMs, editedEndMs: clampedEndMs);
            })
            .Where(range => !range.Enabled || range.EditedEndMs > range.EditedStartMs + Epsilon)
            .ToList();

        return SegmentVolumeValidator.Normalize(new SegmentVolumeDocument
        {
            SchemaVersion = document.SchemaVersion,
            SourceDurationMs = document.SourceDurationMs,
            EditedDurationMs = normalizedEditedDurationMs,
            Ranges = retainedRanges,
        });
    }

    private static SegmentVolumeDocument UpdateRange(
        SegmentVolumeDocument document,
        string rangeId,
        Action<List<SegmentVolumeRange>, int, SegmentVolumeDocument> update)
    {
        ArgumentNullException.ThrowIfNull(rangeId);
        ArgumentNullException.ThrowIfNull(update);

        SegmentVolumeDocument normalizedDocument = SegmentVolumeValidator.Normalize(document);
        List<SegmentVolumeRange> ranges = normalizedDocument.Ranges.ToList();
        int index = ranges.FindIndex(range => string.Equals(range.Id, rangeId, StringComparison.Ordinal));
        if (index < 0)
            return normalizedDocument;

        update(ranges, index, normalizedDocument);
        return Normalize(normalizedDocument, ranges);
    }

    private static SegmentVolumeDocument Normalize(SegmentVolumeDocument document, List<SegmentVolumeRange> ranges)
        => SegmentVolumeValidator.Normalize(new SegmentVolumeDocument
        {
            SchemaVersion = document.SchemaVersion,
            SourceDurationMs = document.SourceDurationMs,
            EditedDurationMs = document.EditedDurationMs,
            Ranges = ranges,
        });

    private static double ClampStartForIndex(
        IReadOnlyList<SegmentVolumeRange> ranges,
        int index,
        double requestedStartMs,
        double currentEndMs)
    {
        double minimumStartMs = GetPreviousEnabledEnd(ranges, index);
        double maximumStartMs = currentEndMs - MinimumRangeDurationMs;

        if (!double.IsFinite(requestedStartMs))
            requestedStartMs = minimumStartMs;

        if (maximumStartMs < minimumStartMs)
            return minimumStartMs;

        return Math.Clamp(requestedStartMs, minimumStartMs, maximumStartMs);
    }

    private static double ClampEndForIndex(
        IReadOnlyList<SegmentVolumeRange> ranges,
        int index,
        double requestedEndMs,
        double currentStartMs,
        double editedDurationMs)
    {
        double minimumEndMs = currentStartMs + MinimumRangeDurationMs;
        double maximumEndMs = GetNextEnabledStart(ranges, index, editedDurationMs);

        if (!double.IsFinite(requestedEndMs))
            requestedEndMs = minimumEndMs;

        if (maximumEndMs < minimumEndMs)
            return minimumEndMs;

        return Math.Clamp(requestedEndMs, minimumEndMs, maximumEndMs);
    }

    private static double GetPreviousEnabledEnd(IReadOnlyList<SegmentVolumeRange> ranges, int index)
    {
        for (int i = index - 1; i >= 0; i--)
        {
            if (ranges[i].Enabled)
                return ranges[i].EditedEndMs;
        }

        return 0;
    }

    private static double GetNextEnabledStart(IReadOnlyList<SegmentVolumeRange> ranges, int index, double editedDurationMs)
    {
        for (int i = index + 1; i < ranges.Count; i++)
        {
            if (ranges[i].Enabled)
                return ranges[i].EditedStartMs;
        }

        return editedDurationMs;
    }

    private static SegmentVolumeRange CopyRange(
        SegmentVolumeRange range,
        double? editedStartMs = null,
        double? editedEndMs = null,
        double? gain = null) => new()
        {
            Id = range.Id,
            Enabled = range.Enabled,
            EditedStartMs = editedStartMs ?? range.EditedStartMs,
            EditedEndMs = editedEndMs ?? range.EditedEndMs,
            Gain = gain ?? range.Gain,
        };
}
