namespace ScreenStudio.Core.Editing;

public static class SegmentVolumeValidator
{
    private const double Epsilon = 0.0001;

    public static SegmentVolumeDocument Normalize(SegmentVolumeDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.SchemaVersion != SegmentVolumeDocument.CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported segment volume schema version {document.SchemaVersion}. " +
                $"Expected {SegmentVolumeDocument.CurrentSchemaVersion}.");
        }

        if (!IsFiniteNonNegative(document.SourceDurationMs))
            throw new InvalidDataException("Segment volume document source duration must be a non-negative finite number.");

        double editedDurationMs = document.EditedDurationMs;
        if (editedDurationMs <= Epsilon)
            editedDurationMs = document.SourceDurationMs;

        if (!IsFiniteNonNegative(editedDurationMs))
            throw new InvalidDataException("Segment volume document edited duration must be a non-negative finite number.");

        var normalizedRanges = (document.Ranges ?? [])
            .Select(range => NormalizeRange(range, editedDurationMs))
            .OrderBy(range => range.EditedStartMs)
            .ThenBy(range => range.Id, StringComparer.Ordinal)
            .ToList();

        SegmentVolumeRange? previousEnabled = null;
        foreach (SegmentVolumeRange range in normalizedRanges)
        {
            if (!range.Enabled)
                continue;

            if (previousEnabled is not null
                && range.EditedStartMs < previousEnabled.EditedEndMs - Epsilon)
            {
                throw new InvalidDataException(
                    $"Segment volume ranges '{previousEnabled.Id}' and '{range.Id}' overlap. " +
                    "Segment volume authoring requires non-overlapping enabled ranges.");
            }

            previousEnabled = range;
        }

        return new SegmentVolumeDocument
        {
            SchemaVersion = SegmentVolumeDocument.CurrentSchemaVersion,
            SourceDurationMs = document.SourceDurationMs,
            EditedDurationMs = editedDurationMs,
            Ranges = normalizedRanges,
        };
    }

    private static SegmentVolumeRange NormalizeRange(SegmentVolumeRange? range, double editedDurationMs)
    {
        if (range is null)
            throw new InvalidDataException("Segment volume range cannot be null.");

        if (!double.IsFinite(range.EditedStartMs))
            throw new InvalidDataException("Segment volume range start timestamp must be finite.");

        if (!double.IsFinite(range.EditedEndMs))
            throw new InvalidDataException("Segment volume range end timestamp must be finite.");

        if (!double.IsFinite(range.Gain))
            throw new InvalidDataException("Segment volume gain must be finite.");

        double normalizedStartMs = Math.Clamp(range.EditedStartMs, 0, editedDurationMs);
        double normalizedEndMs = Math.Clamp(range.EditedEndMs, 0, editedDurationMs);

        if (range.Enabled && normalizedEndMs <= normalizedStartMs + Epsilon)
        {
            throw new InvalidDataException(
                "Enabled segment volume ranges must have an end timestamp after the start timestamp.");
        }

        if (!range.Enabled && normalizedEndMs < normalizedStartMs)
            normalizedEndMs = normalizedStartMs;

        return new SegmentVolumeRange
        {
            Id = NormalizeId(range.Id),
            Enabled = range.Enabled,
            EditedStartMs = normalizedStartMs,
            EditedEndMs = normalizedEndMs,
            Gain = Math.Clamp(range.Gain, 0.0, 2.0),
        };
    }

    private static string NormalizeId(string? id)
        => string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString("N") : id.Trim();

    private static bool IsFiniteNonNegative(double value)
        => !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0;
}
