namespace ScreenStudio.Core.Editing;

public static class WebcamLayoutEditOperations
{
    private const double Epsilon = 0.0001;
    private const double MinimumRangeDurationMs = Epsilon * 2;

    public static WebcamLayoutDocument AddEvent(WebcamLayoutDocument document, WebcamLayoutEvent webcamEvent)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(webcamEvent);

        return Normalize(document, [.. document.Events, webcamEvent]);
    }

    public static WebcamLayoutDocument SetEventRange(
        WebcamLayoutDocument document,
        string eventId,
        double requestedStartMs,
        double requestedEndMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateEvent(document, eventId, (events, index, normalizedDocument) =>
        {
            WebcamLayoutEvent current = events[index];
            double clampedStartMs = ClampStartForIndex(events, index, requestedStartMs, current.EditedEndMs);
            double clampedEndMs = ClampEndForIndex(events, index, requestedEndMs, clampedStartMs, normalizedDocument.EditedDurationMs);
            events[index] = CopyEvent(current, editedStartMs: clampedStartMs, editedEndMs: clampedEndMs);
        });
    }

    public static WebcamLayoutDocument SetEventStart(WebcamLayoutDocument document, string eventId, double requestedStartMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateEvent(document, eventId, (events, index, _) =>
        {
            WebcamLayoutEvent current = events[index];
            double clampedStartMs = ClampStartForIndex(events, index, requestedStartMs, current.EditedEndMs);
            events[index] = CopyEvent(current, editedStartMs: clampedStartMs);
        });
    }

    public static WebcamLayoutDocument SetEventEnd(WebcamLayoutDocument document, string eventId, double requestedEndMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateEvent(document, eventId, (events, index, normalizedDocument) =>
        {
            WebcamLayoutEvent current = events[index];
            double clampedEndMs = ClampEndForIndex(events, index, requestedEndMs, current.EditedStartMs, normalizedDocument.EditedDurationMs);
            events[index] = CopyEvent(current, editedEndMs: clampedEndMs);
        });
    }

    public static WebcamLayoutDocument MoveEvent(WebcamLayoutDocument document, string eventId, double deltaMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateEvent(document, eventId, (events, index, normalizedDocument) =>
        {
            WebcamLayoutEvent current = events[index];
            double widthMs = current.EditedEndMs - current.EditedStartMs;

            double minimumStartMs = GetPreviousEnabledEnd(events, index);
            double maximumStartMs = GetNextEnabledStart(events, index, normalizedDocument.EditedDurationMs) - widthMs;
            if (maximumStartMs < minimumStartMs)
                maximumStartMs = minimumStartMs;

            double requestedStartMs = current.EditedStartMs + deltaMs;
            double clampedStartMs = Math.Clamp(requestedStartMs, minimumStartMs, maximumStartMs);
            events[index] = CopyEvent(current, editedStartMs: clampedStartMs, editedEndMs: clampedStartMs + widthMs);
        });
    }

    public static WebcamLayoutDocument SetMode(WebcamLayoutDocument document, string eventId, WebcamLayoutMode mode)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateEvent(document, eventId, (events, index, _) =>
        {
            WebcamLayoutEvent current = events[index];
            events[index] = CopyEvent(current, mode: mode);
        });
    }

    public static WebcamLayoutDocument DeleteEvent(WebcamLayoutDocument document, string eventId)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(eventId);

        List<WebcamLayoutEvent> events = document.Events
            .Where(webcamEvent => !string.Equals(webcamEvent.Id, eventId, StringComparison.Ordinal))
            .ToList();

        return Normalize(document, events);
    }

    public static WebcamLayoutDocument ClearEvents(WebcamLayoutDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Normalize(document, []);
    }

    public static WebcamLayoutDocument RebaseEditedDuration(WebcamLayoutDocument document, double editedDurationMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        double normalizedEditedDurationMs = Math.Max(0, editedDurationMs);
        List<WebcamLayoutEvent> retainedEvents = document.Events
            .Select(webcamEvent =>
            {
                double clampedStartMs = Math.Min(webcamEvent.EditedStartMs, normalizedEditedDurationMs);
                double clampedEndMs = Math.Min(webcamEvent.EditedEndMs, normalizedEditedDurationMs);
                return CopyEvent(webcamEvent, clampedStartMs, clampedEndMs);
            })
            .Where(webcamEvent => !webcamEvent.Enabled || webcamEvent.EditedEndMs > webcamEvent.EditedStartMs + Epsilon)
            .ToList();

        return WebcamLayoutValidator.Normalize(new WebcamLayoutDocument
        {
            SchemaVersion = document.SchemaVersion,
            SourceDurationMs = document.SourceDurationMs,
            EditedDurationMs = normalizedEditedDurationMs,
            Events = retainedEvents,
        });
    }

    private static WebcamLayoutDocument UpdateEvent(
        WebcamLayoutDocument document,
        string eventId,
        Action<List<WebcamLayoutEvent>, int, WebcamLayoutDocument> update)
    {
        ArgumentNullException.ThrowIfNull(eventId);
        ArgumentNullException.ThrowIfNull(update);

        WebcamLayoutDocument normalizedDocument = WebcamLayoutValidator.Normalize(document);
        List<WebcamLayoutEvent> events = normalizedDocument.Events.ToList();
        int index = events.FindIndex(webcamEvent => string.Equals(webcamEvent.Id, eventId, StringComparison.Ordinal));
        if (index < 0)
            return normalizedDocument;

        update(events, index, normalizedDocument);
        return Normalize(normalizedDocument, events);
    }

    private static WebcamLayoutDocument Normalize(WebcamLayoutDocument document, List<WebcamLayoutEvent> events)
        => WebcamLayoutValidator.Normalize(new WebcamLayoutDocument
        {
            SchemaVersion = document.SchemaVersion,
            SourceDurationMs = document.SourceDurationMs,
            EditedDurationMs = document.EditedDurationMs,
            Events = events,
        });

    private static double ClampStartForIndex(
        IReadOnlyList<WebcamLayoutEvent> events,
        int index,
        double requestedStartMs,
        double currentEndMs)
    {
        double minimumStartMs = GetPreviousEnabledEnd(events, index);
        double maximumStartMs = currentEndMs - MinimumRangeDurationMs;

        if (!double.IsFinite(requestedStartMs))
            requestedStartMs = minimumStartMs;

        if (maximumStartMs < minimumStartMs)
            return minimumStartMs;

        return Math.Clamp(requestedStartMs, minimumStartMs, maximumStartMs);
    }

    private static double ClampEndForIndex(
        IReadOnlyList<WebcamLayoutEvent> events,
        int index,
        double requestedEndMs,
        double currentStartMs,
        double editedDurationMs)
    {
        double minimumEndMs = currentStartMs + MinimumRangeDurationMs;
        double maximumEndMs = GetNextEnabledStart(events, index, editedDurationMs);

        if (!double.IsFinite(requestedEndMs))
            requestedEndMs = minimumEndMs;

        if (maximumEndMs < minimumEndMs)
            return minimumEndMs;

        return Math.Clamp(requestedEndMs, minimumEndMs, maximumEndMs);
    }

    private static double GetPreviousEnabledEnd(IReadOnlyList<WebcamLayoutEvent> events, int index)
    {
        for (int i = index - 1; i >= 0; i--)
        {
            if (events[i].Enabled)
                return events[i].EditedEndMs;
        }

        return 0;
    }

    private static double GetNextEnabledStart(IReadOnlyList<WebcamLayoutEvent> events, int index, double editedDurationMs)
    {
        for (int i = index + 1; i < events.Count; i++)
        {
            if (events[i].Enabled)
                return events[i].EditedStartMs;
        }

        return editedDurationMs;
    }

    private static WebcamLayoutEvent CopyEvent(
        WebcamLayoutEvent webcamEvent,
        double? editedStartMs = null,
        double? editedEndMs = null,
        WebcamLayoutMode? mode = null) => new()
        {
            Id = webcamEvent.Id,
            Enabled = webcamEvent.Enabled,
            EditedStartMs = editedStartMs ?? webcamEvent.EditedStartMs,
            EditedEndMs = editedEndMs ?? webcamEvent.EditedEndMs,
            Mode = mode ?? webcamEvent.Mode,
        };
}
