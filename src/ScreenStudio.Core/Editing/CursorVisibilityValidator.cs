namespace ScreenStudio.Core.Editing;

public static class CursorVisibilityValidator
{
    private const double Epsilon = 0.0001;

    public static CursorVisibilityDocument Normalize(CursorVisibilityDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.SchemaVersion != CursorVisibilityDocument.CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported cursor visibility schema version {document.SchemaVersion}. " +
                $"Expected {CursorVisibilityDocument.CurrentSchemaVersion}.");
        }

        if (!IsFiniteNonNegative(document.SourceDurationMs))
            throw new InvalidDataException("Cursor visibility document source duration must be a non-negative finite number.");

        double editedDurationMs = document.EditedDurationMs;
        if (editedDurationMs <= Epsilon)
            editedDurationMs = document.SourceDurationMs;

        if (!IsFiniteNonNegative(editedDurationMs))
            throw new InvalidDataException("Cursor visibility document edited duration must be a non-negative finite number.");

        var normalizedRanges = (document.Ranges ?? [])
            .Select(range => NormalizeRange(range, editedDurationMs))
            .OrderBy(range => range.EditedStartMs)
            .ThenBy(range => range.Id, StringComparer.Ordinal)
            .ToList();

        CursorVisibilityRange? previousEnabled = null;
        foreach (CursorVisibilityRange range in normalizedRanges)
        {
            if (!range.Enabled)
                continue;

            if (previousEnabled is not null
                && range.EditedStartMs < previousEnabled.EditedEndMs - Epsilon)
            {
                throw new InvalidDataException(
                    $"Cursor visibility ranges '{previousEnabled.Id}' and '{range.Id}' overlap. " +
                    "Cursor visibility authoring requires non-overlapping enabled ranges.");
            }

            previousEnabled = range;
        }

        return new CursorVisibilityDocument
        {
            SchemaVersion = CursorVisibilityDocument.CurrentSchemaVersion,
            SourceDurationMs = document.SourceDurationMs,
            EditedDurationMs = editedDurationMs,
            Ranges = normalizedRanges,
        };
    }

    private static CursorVisibilityRange NormalizeRange(CursorVisibilityRange? range, double editedDurationMs)
    {
        if (range is null)
            throw new InvalidDataException("Cursor visibility range cannot be null.");

        if (double.IsNaN(range.EditedStartMs) || double.IsInfinity(range.EditedStartMs))
            throw new InvalidDataException("Cursor visibility range start timestamp must be finite.");

        if (double.IsNaN(range.EditedEndMs) || double.IsInfinity(range.EditedEndMs))
            throw new InvalidDataException("Cursor visibility range end timestamp must be finite.");

        if (range.EditedStartMs < -Epsilon || range.EditedStartMs > editedDurationMs + Epsilon)
            throw new InvalidDataException("Cursor visibility range start timestamp must be within the edited timeline duration.");

        if (range.EditedEndMs < -Epsilon || range.EditedEndMs > editedDurationMs + Epsilon)
            throw new InvalidDataException("Cursor visibility range end timestamp must be within the edited timeline duration.");

        double normalizedStartMs = Math.Clamp(range.EditedStartMs, 0, editedDurationMs);
        double normalizedEndMs = Math.Clamp(range.EditedEndMs, 0, editedDurationMs);

        if (range.Enabled && normalizedEndMs <= normalizedStartMs + Epsilon)
        {
            throw new InvalidDataException(
                "Enabled cursor visibility ranges must have an end timestamp after the start timestamp.");
        }

        if (!range.Enabled && normalizedEndMs < normalizedStartMs)
            normalizedEndMs = normalizedStartMs;

        return new CursorVisibilityRange
        {
            Id = NormalizeId(range.Id),
            Enabled = range.Enabled,
            EditedStartMs = normalizedStartMs,
            EditedEndMs = normalizedEndMs,
        };
    }

    private static string NormalizeId(string? id)
        => string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString("N") : id.Trim();

    private static bool IsFiniteNonNegative(double value)
        => !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0;
}
