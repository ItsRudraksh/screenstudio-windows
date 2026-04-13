namespace ScreenStudio.Core.Editing;

public static class CursorVisibilityEditOperations
{
    private const double Epsilon = 0.0001;
    private const double MinimumRangeDurationMs = Epsilon * 2;

    public static CursorVisibilityDocument AddRange(CursorVisibilityDocument document, CursorVisibilityRange range)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(range);

        return Normalize(document, [.. document.Ranges, range]);
    }

    public static CursorVisibilityDocument SetRange(CursorVisibilityDocument document, string rangeId, double requestedStartMs, double requestedEndMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateRange(document, rangeId, (ranges, index, normalizedDocument) =>
        {
            CursorVisibilityRange current = ranges[index];
            double clampedStartMs = ClampStartForIndex(ranges, index, requestedStartMs, current.EditedEndMs);
            double clampedEndMs = ClampEndForIndex(ranges, index, requestedEndMs, clampedStartMs, normalizedDocument.EditedDurationMs);
            ranges[index] = CopyRange(current, editedStartMs: clampedStartMs, editedEndMs: clampedEndMs);
        });
    }

    public static CursorVisibilityDocument SetRangeStart(CursorVisibilityDocument document, string rangeId, double requestedStartMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateRange(document, rangeId, (ranges, index, _) =>
        {
            CursorVisibilityRange current = ranges[index];
            double clampedStartMs = ClampStartForIndex(ranges, index, requestedStartMs, current.EditedEndMs);
            ranges[index] = CopyRange(current, editedStartMs: clampedStartMs);
        });
    }

    public static CursorVisibilityDocument SetRangeEnd(CursorVisibilityDocument document, string rangeId, double requestedEndMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateRange(document, rangeId, (ranges, index, normalizedDocument) =>
        {
            CursorVisibilityRange current = ranges[index];
            double clampedEndMs = ClampEndForIndex(ranges, index, requestedEndMs, current.EditedStartMs, normalizedDocument.EditedDurationMs);
            ranges[index] = CopyRange(current, editedEndMs: clampedEndMs);
        });
    }

    public static CursorVisibilityDocument MoveRange(CursorVisibilityDocument document, string rangeId, double deltaMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateRange(document, rangeId, (ranges, index, normalizedDocument) =>
        {
            CursorVisibilityRange current = ranges[index];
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

    public static CursorVisibilityDocument DeleteRange(CursorVisibilityDocument document, string rangeId)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(rangeId);

        List<CursorVisibilityRange> ranges = document.Ranges
            .Where(range => !string.Equals(range.Id, rangeId, StringComparison.Ordinal))
            .ToList();

        return Normalize(document, ranges);
    }

    public static CursorVisibilityDocument ClearRanges(CursorVisibilityDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Normalize(document, []);
    }

    public static CursorVisibilityDocument RebaseEditedDuration(CursorVisibilityDocument document, double editedDurationMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        double normalizedEditedDurationMs = Math.Max(0, editedDurationMs);
        List<CursorVisibilityRange> retainedRanges = document.Ranges
            .Select(range =>
            {
                double clampedStartMs = Math.Min(range.EditedStartMs, normalizedEditedDurationMs);
                double clampedEndMs = Math.Min(range.EditedEndMs, normalizedEditedDurationMs);
                return CopyRange(range, clampedStartMs, clampedEndMs);
            })
            .Where(range => !range.Enabled || range.EditedEndMs > range.EditedStartMs + Epsilon)
            .ToList();

        return CursorVisibilityValidator.Normalize(new CursorVisibilityDocument
        {
            SchemaVersion = document.SchemaVersion,
            SourceDurationMs = document.SourceDurationMs,
            EditedDurationMs = normalizedEditedDurationMs,
            Ranges = retainedRanges,
        });
    }

    private static CursorVisibilityDocument UpdateRange(
        CursorVisibilityDocument document,
        string rangeId,
        Action<List<CursorVisibilityRange>, int, CursorVisibilityDocument> update)
    {
        ArgumentNullException.ThrowIfNull(rangeId);
        ArgumentNullException.ThrowIfNull(update);

        CursorVisibilityDocument normalizedDocument = CursorVisibilityValidator.Normalize(document);
        List<CursorVisibilityRange> ranges = normalizedDocument.Ranges.ToList();
        int index = ranges.FindIndex(range => string.Equals(range.Id, rangeId, StringComparison.Ordinal));
        if (index < 0)
            return normalizedDocument;

        update(ranges, index, normalizedDocument);
        return Normalize(normalizedDocument, ranges);
    }

    private static CursorVisibilityDocument Normalize(CursorVisibilityDocument document, List<CursorVisibilityRange> ranges)
        => CursorVisibilityValidator.Normalize(new CursorVisibilityDocument
        {
            SchemaVersion = document.SchemaVersion,
            SourceDurationMs = document.SourceDurationMs,
            EditedDurationMs = document.EditedDurationMs,
            Ranges = ranges,
        });

    private static double ClampStartForIndex(
        IReadOnlyList<CursorVisibilityRange> ranges,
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
        IReadOnlyList<CursorVisibilityRange> ranges,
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

    private static double GetPreviousEnabledEnd(IReadOnlyList<CursorVisibilityRange> ranges, int index)
    {
        for (int i = index - 1; i >= 0; i--)
        {
            if (ranges[i].Enabled)
                return ranges[i].EditedEndMs;
        }

        return 0;
    }

    private static double GetNextEnabledStart(IReadOnlyList<CursorVisibilityRange> ranges, int index, double editedDurationMs)
    {
        for (int i = index + 1; i < ranges.Count; i++)
        {
            if (ranges[i].Enabled)
                return ranges[i].EditedStartMs;
        }

        return editedDurationMs;
    }

    private static CursorVisibilityRange CopyRange(
        CursorVisibilityRange range,
        double? editedStartMs = null,
        double? editedEndMs = null) => new()
        {
            Id = range.Id,
            Enabled = range.Enabled,
            EditedStartMs = editedStartMs ?? range.EditedStartMs,
            EditedEndMs = editedEndMs ?? range.EditedEndMs,
        };
}
