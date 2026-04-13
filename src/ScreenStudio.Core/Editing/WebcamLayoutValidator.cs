namespace ScreenStudio.Core.Editing;

public static class WebcamLayoutValidator
{
    private const double Epsilon = 0.0001;

    public static WebcamLayoutDocument Normalize(WebcamLayoutDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.SchemaVersion is not 1 and not WebcamLayoutDocument.CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported webcam layout schema version {document.SchemaVersion}. " +
                $"Expected 1 or {WebcamLayoutDocument.CurrentSchemaVersion}.");
        }

        if (!IsFiniteNonNegative(document.SourceDurationMs))
            throw new InvalidDataException("Webcam layout document source duration must be a non-negative finite number.");

        double editedDurationMs = document.EditedDurationMs;
        if (editedDurationMs <= Epsilon)
            editedDurationMs = document.SourceDurationMs;

        if (!IsFiniteNonNegative(editedDurationMs))
            throw new InvalidDataException("Webcam layout document edited duration must be a non-negative finite number.");

        List<WebcamLayoutEvent> normalizedEvents = document.SchemaVersion == 1
            ? NormalizeLegacyEvents(document.Events ?? [], editedDurationMs)
            : NormalizeRangeEvents(document.Events ?? [], editedDurationMs);

        return new WebcamLayoutDocument
        {
            SchemaVersion = WebcamLayoutDocument.CurrentSchemaVersion,
            SourceDurationMs = document.SourceDurationMs,
            EditedDurationMs = editedDurationMs,
            Events = normalizedEvents,
        };
    }

    private static List<WebcamLayoutEvent> NormalizeLegacyEvents(
        IEnumerable<WebcamLayoutEvent> sourceEvents,
        double editedDurationMs)
    {
        var normalized = sourceEvents
            .Select(webcamEvent => NormalizeLegacyEvent(webcamEvent, editedDurationMs))
            .OrderBy(webcamEvent => webcamEvent.EditedStartMs)
            .ThenBy(webcamEvent => webcamEvent.Id, StringComparer.Ordinal)
            .ToList();

        int enabledCount = normalized.Count(webcamEvent => webcamEvent.Enabled);
        if (enabledCount <= 1)
        {
            for (int i = 0; i < normalized.Count; i++)
            {
                WebcamLayoutEvent webcamEvent = normalized[i];
                if (!webcamEvent.Enabled)
                    continue;

                normalized[i] = CopyEvent(webcamEvent, webcamEvent.EditedStartMs, editedDurationMs);
            }

            return normalized;
        }

        List<int> enabledIndexes = [];
        for (int i = 0; i < normalized.Count; i++)
        {
            if (normalized[i].Enabled)
                enabledIndexes.Add(i);
        }

        for (int i = 0; i < enabledIndexes.Count; i++)
        {
            int currentIndex = enabledIndexes[i];
            double startMs = normalized[currentIndex].EditedStartMs;
            double endMs = i + 1 < enabledIndexes.Count
                ? normalized[enabledIndexes[i + 1]].EditedStartMs
                : editedDurationMs;

            if (endMs < startMs)
                endMs = startMs;

            normalized[currentIndex] = CopyEvent(normalized[currentIndex], startMs, endMs);
        }

        return normalized;
    }

    private static List<WebcamLayoutEvent> NormalizeRangeEvents(
        IEnumerable<WebcamLayoutEvent> sourceEvents,
        double editedDurationMs)
    {
        var normalized = sourceEvents
            .Select(webcamEvent => NormalizeRangeEvent(webcamEvent, editedDurationMs))
            .OrderBy(webcamEvent => webcamEvent.EditedStartMs)
            .ThenBy(webcamEvent => webcamEvent.Id, StringComparer.Ordinal)
            .ToList();

        WebcamLayoutEvent? previousEnabled = null;
        foreach (WebcamLayoutEvent webcamEvent in normalized)
        {
            if (!webcamEvent.Enabled)
                continue;

            if (previousEnabled is not null
                && webcamEvent.EditedStartMs < previousEnabled.EditedEndMs - Epsilon)
            {
                throw new InvalidDataException(
                    $"Webcam layout ranges '{previousEnabled.Id}' and '{webcamEvent.Id}' overlap. " +
                    "Webcam layout authoring requires non-overlapping enabled ranges.");
            }

            previousEnabled = webcamEvent;
        }

        return normalized;
    }

    private static WebcamLayoutEvent NormalizeLegacyEvent(WebcamLayoutEvent? webcamEvent, double editedDurationMs)
    {
        if (webcamEvent is null)
            throw new InvalidDataException("Webcam layout event cannot be null.");

        if (!Enum.IsDefined(webcamEvent.Mode))
            throw new InvalidDataException("Webcam layout event mode is invalid.");

        double timestampMs = webcamEvent.EditedTimestampMs
            ?? webcamEvent.EditedStartMs;

        if (double.IsNaN(timestampMs) || double.IsInfinity(timestampMs))
            throw new InvalidDataException("Webcam layout event timestamp must be finite.");

        if (timestampMs < -Epsilon || timestampMs > editedDurationMs + Epsilon)
            throw new InvalidDataException("Webcam layout event timestamp must be within the edited timeline duration.");

        double normalizedTimestampMs = Math.Clamp(timestampMs, 0, editedDurationMs);
        return new WebcamLayoutEvent
        {
            Id = NormalizeId(webcamEvent.Id),
            EditedStartMs = normalizedTimestampMs,
            EditedEndMs = normalizedTimestampMs,
            Mode = webcamEvent.Mode,
            Enabled = webcamEvent.Enabled,
        };
    }

    private static WebcamLayoutEvent NormalizeRangeEvent(WebcamLayoutEvent? webcamEvent, double editedDurationMs)
    {
        if (webcamEvent is null)
            throw new InvalidDataException("Webcam layout event cannot be null.");

        if (!Enum.IsDefined(webcamEvent.Mode))
            throw new InvalidDataException("Webcam layout event mode is invalid.");

        if (double.IsNaN(webcamEvent.EditedStartMs) || double.IsInfinity(webcamEvent.EditedStartMs))
            throw new InvalidDataException("Webcam layout event start timestamp must be finite.");

        if (double.IsNaN(webcamEvent.EditedEndMs) || double.IsInfinity(webcamEvent.EditedEndMs))
            throw new InvalidDataException("Webcam layout event end timestamp must be finite.");

        if (webcamEvent.EditedStartMs < -Epsilon || webcamEvent.EditedStartMs > editedDurationMs + Epsilon)
            throw new InvalidDataException("Webcam layout event start timestamp must be within the edited timeline duration.");

        if (webcamEvent.EditedEndMs < -Epsilon || webcamEvent.EditedEndMs > editedDurationMs + Epsilon)
            throw new InvalidDataException("Webcam layout event end timestamp must be within the edited timeline duration.");

        double normalizedStartMs = Math.Clamp(webcamEvent.EditedStartMs, 0, editedDurationMs);
        double normalizedEndMs = Math.Clamp(webcamEvent.EditedEndMs, 0, editedDurationMs);

        if (webcamEvent.Enabled && normalizedEndMs <= normalizedStartMs + Epsilon)
        {
            throw new InvalidDataException(
                "Enabled webcam layout ranges must have an end timestamp after the start timestamp.");
        }

        if (!webcamEvent.Enabled && normalizedEndMs < normalizedStartMs)
            normalizedEndMs = normalizedStartMs;

        return new WebcamLayoutEvent
        {
            Id = NormalizeId(webcamEvent.Id),
            EditedStartMs = normalizedStartMs,
            EditedEndMs = normalizedEndMs,
            Mode = webcamEvent.Mode,
            Enabled = webcamEvent.Enabled,
        };
    }

    private static WebcamLayoutEvent CopyEvent(WebcamLayoutEvent webcamEvent, double startMs, double endMs) => new()
    {
        Id = webcamEvent.Id,
        EditedStartMs = startMs,
        EditedEndMs = endMs,
        Mode = webcamEvent.Mode,
        Enabled = webcamEvent.Enabled,
    };

    private static string NormalizeId(string? id)
        => string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString("N") : id.Trim();

    private static bool IsFiniteNonNegative(double value)
        => !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0;
}
