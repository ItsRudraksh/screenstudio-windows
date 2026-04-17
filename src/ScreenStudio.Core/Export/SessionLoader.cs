using System.Text.Json;
using ScreenStudio.Core.Editing;
using ScreenStudio.Core.PostProcessing;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Export;

/// <summary>All data from a completed recording session, ready for compositing.</summary>
public sealed class RecordingSessionData
{
    public required string SessionDir { get; init; }
    public required string ScreenVideoPath { get; init; }
    public required string? SystemAudioPath { get; init; }
    public required string? MicAudioPath { get; init; }
    public required string? WebcamVideoPath { get; init; }
    public required ResolvedSessionMedia Media { get; init; }
    public required ResolvedSessionCapabilities Capabilities { get; init; }
    public RecordingRuntimeDocument? RecordingRuntime { get; init; }
    public IReadOnlyList<RecordingSessionSpanData> Spans { get; init; } = Array.Empty<RecordingSessionSpanData>();
    public required SessionMetadata Metadata { get; init; }
    public required ExportSettings? InitialExportSettings { get; init; }
    public required RecordingRegionContract? RecordingRegion { get; init; }
    public required RecordingCaptureIntentContract? RecordingCaptureIntent { get; init; }
    public required TimelineEditDocument TimelineEdits { get; set; }
    public required ManualZoomDocument ManualZoom { get; set; }
    public required WebcamLayoutDocument WebcamLayout { get; set; }
    public required CursorVisibilityDocument CursorVisibility { get; set; }
    public required SegmentVolumeDocument SegmentVolume { get; set; }
    public required CursorPoint[] CursorEvents { get; init; }
    public required ClickEventData[] ClickEvents { get; init; }
    public required KeyboardEventData[] KeyboardEvents { get; init; }

    public bool UsesSegmentedPrimaryVideo
        => Spans.Count > 1
            || Media.PrimaryScreenSource?.IsSegmented == true;
}

public sealed class RecordingSessionSpanData
{
    public required string Id { get; init; }
    public required double StartOffsetMs { get; init; }
    public double? DurationMs { get; init; }
    public required string PrimaryVideoSourceId { get; init; }
    public required string PrimaryVideoSegmentId { get; init; }
    public required string PrimaryVideoPath { get; init; }
    public string? WebcamVideoSourceId { get; init; }
    public string? WebcamVideoSegmentId { get; init; }
    public string? WebcamVideoPath { get; init; }
    public double? WebcamStartOffsetMs { get; init; }
    public string? SystemAudioSourceId { get; init; }
    public string? SystemAudioSegmentId { get; init; }
    public string? SystemAudioPath { get; init; }
    public double? SystemAudioStartOffsetMs { get; init; }
    public string? MicrophoneAudioSourceId { get; init; }
    public string? MicrophoneAudioSegmentId { get; init; }
    public string? MicrophoneAudioPath { get; init; }
    public double? MicrophoneAudioStartOffsetMs { get; init; }
}

/// <summary>Deserialized keyboard event from keyboard_events.json.</summary>
public readonly record struct KeyboardEventData(
    string KeyLabel, int VkCode, bool IsDown,
    bool Ctrl, bool Shift, bool Alt, bool Win,
    double TimestampMs);

/// <summary>
/// Loads all session data from a completed recording folder.
/// </summary>
public static class SessionLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// Loads all session data from a completed recording folder.
    /// Validates that screen.mp4 and session_metadata.json exist.
    /// Audio files and event files are optional (may be empty arrays / null paths).
    /// </summary>
    public static RecordingSessionData Load(string sessionDir)
    {
        if (!Directory.Exists(sessionDir))
            throw new DirectoryNotFoundException($"Session directory not found: {sessionDir}");

        string metaPath = Path.Combine(sessionDir, "session_metadata.json");
        if (!File.Exists(metaPath))
            throw new FileNotFoundException(
                $"session_metadata.json not found in session directory: {sessionDir}", metaPath);

        SessionMetadata metadata = JsonSerializer.Deserialize<SessionMetadata>(
            File.ReadAllText(metaPath), JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize session_metadata.json");

        ResolvedSessionMedia media = SessionMediaSourceResolver.Resolve(sessionDir);
        RecordingRuntimeDocument? recordingRuntime = TryLoadRecordingRuntime(sessionDir, out bool runtimeUnreadable);
        IReadOnlyList<RecordingSessionSpanData> spans = BuildSessionSpans(
            sessionDir,
            media,
            recordingRuntime,
            metadata,
            runtimeUnreadable);
        string screenVideoPath = ResolvePrimaryVideoPath(sessionDir, media, spans);
        string? webcamVideoPath = TryGetContinuousPath(media.WebcamSource);
        string? systemAudioPath = TryGetContinuousPath(media.SystemAudioSource);
        string? micAudioPath = TryGetContinuousPath(media.MicrophoneAudioSource);

        SessionProjectSettingsDocument? projectSettings = TryLoadSessionProjectSettings(sessionDir);
        TimelineEditDocument timelineEdits = TimelineEditDocument.LoadOrDefault(sessionDir, metadata.DurationMs);
        double editedDurationMs = TimelineValidator.Compile(timelineEdits).EditedDurationMs;
        ManualZoomDocument manualZoom = ManualZoomDocument.LoadOrDefault(sessionDir, metadata.DurationMs, editedDurationMs);
        WebcamLayoutDocument webcamLayout = WebcamLayoutDocument.LoadOrDefault(sessionDir, metadata.DurationMs, editedDurationMs);
        CursorVisibilityDocument cursorVisibility = CursorVisibilityDocument.LoadOrDefault(sessionDir, metadata.DurationMs, editedDurationMs);
        SegmentVolumeDocument segmentVolume = SegmentVolumeDocument.LoadOrDefault(sessionDir, metadata.DurationMs, editedDurationMs);

        // Load cursor events
        CursorPoint[] cursorEvents = LoadCursorEvents(sessionDir);

        // Load click events
        ClickEventData[] clickEvents = LoadClickEvents(sessionDir);

        // Load keyboard events
        KeyboardEventData[] keyboardEvents = LoadKeyboardEvents(sessionDir);

        return new RecordingSessionData
        {
            SessionDir = sessionDir,
            ScreenVideoPath = screenVideoPath,
            SystemAudioPath = systemAudioPath,
            MicAudioPath    = micAudioPath,
            WebcamVideoPath = webcamVideoPath,
            Media = media,
            Capabilities = media.Capabilities,
            RecordingRuntime = recordingRuntime,
            Spans = spans,
            Metadata        = metadata,
            InitialExportSettings = projectSettings?.InitialExportSettings.Clone(),
            RecordingRegion = projectSettings?.RecordingRegion?.Clone(),
            RecordingCaptureIntent = projectSettings?.RecordingCaptureIntent?.Clone(),
            TimelineEdits = timelineEdits,
            ManualZoom = manualZoom,
            WebcamLayout = webcamLayout,
            CursorVisibility = cursorVisibility,
            SegmentVolume = segmentVolume,
            CursorEvents = cursorEvents,
            ClickEvents = clickEvents,
            KeyboardEvents = keyboardEvents,
        };
    }

    private static string ResolvePrimaryVideoPath(
        string sessionDir,
        ResolvedSessionMedia media,
        IReadOnlyList<RecordingSessionSpanData> spans)
    {
        if (media.PrimaryScreenSource?.TryGetContinuousPath(out string? videoPath) == true && videoPath is not null)
            return videoPath;

        if (spans.Count > 0 && File.Exists(spans[0].PrimaryVideoPath))
            return spans[0].PrimaryVideoPath;

        throw new FileNotFoundException(
            $"No primary screen source is available for session: {sessionDir}",
            Path.Combine(sessionDir, SessionStoragePaths.ScreenVideoFileName));
    }

    private static string? TryGetContinuousPath(ResolvedSessionMediaSource? source)
    {
        return source?.TryGetContinuousPath(out string? fullPath) == true
            ? fullPath
            : null;
    }

    private static SessionProjectSettingsDocument? TryLoadSessionProjectSettings(string sessionDir)
    {
        string path = SessionProjectSettingsDocument.GetPath(sessionDir);
        if (!File.Exists(path))
            return null;

        try
        {
            return SessionProjectSettingsDocument.Load(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return null;
        }
    }

    private static RecordingRuntimeDocument? TryLoadRecordingRuntime(string sessionDir, out bool unreadable)
    {
        unreadable = false;
        string path = RecordingRuntimeDocument.GetPath(sessionDir);
        if (!File.Exists(path))
            return null;

        try
        {
            return RecordingRuntimeDocument.Load(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            unreadable = true;
            return null;
        }
    }

    private static IReadOnlyList<RecordingSessionSpanData> BuildSessionSpans(
        string sessionDir,
        ResolvedSessionMedia media,
        RecordingRuntimeDocument? runtime,
        SessionMetadata metadata,
        bool runtimeUnreadable)
    {
        ResolvedSessionMediaSource primarySource = media.PrimaryScreenSource
            ?? throw new FileNotFoundException(
                $"No primary screen source is available for session: {sessionDir}",
                Path.Combine(sessionDir, SessionStoragePaths.ScreenVideoFileName));

        if (runtime is not null)
            return BuildRuntimeBackedSpans(runtime, media, metadata);

        if (runtimeUnreadable && primarySource.IsSegmented)
        {
            throw new InvalidDataException(
                "recording_runtime.json could not be read for a segmented session that depends on segmented topology.");
        }

        if (primarySource.TryGetContinuousPath(out string? primaryPath) && primaryPath is not null)
        {
            ResolvedSessionMediaSegment primarySegment = primarySource.Segments[0];
            return
            [
                new RecordingSessionSpanData
                {
                    Id = "span-001",
                    StartOffsetMs = 0,
                    DurationMs = metadata.DurationMs,
                    PrimaryVideoSourceId = primarySource.Id,
                    PrimaryVideoSegmentId = primarySegment.Id,
                    PrimaryVideoPath = primaryPath,
                    WebcamVideoSourceId = media.WebcamSource?.Id,
                    WebcamVideoSegmentId = media.WebcamSource?.Segments.FirstOrDefault()?.Id,
                    WebcamVideoPath = TryGetContinuousPath(media.WebcamSource),
                    WebcamStartOffsetMs = GetLegacyOffsetMs(metadata.WebcamStartOffsetTicks, metadata.ClockFrequency),
                    SystemAudioSourceId = media.SystemAudioSource?.Id,
                    SystemAudioSegmentId = media.SystemAudioSource?.Segments.FirstOrDefault()?.Id,
                    SystemAudioPath = TryGetContinuousPath(media.SystemAudioSource),
                    SystemAudioStartOffsetMs = GetLegacyOffsetMs(metadata.SystemAudioStartOffsetTicks, metadata.ClockFrequency),
                    MicrophoneAudioSourceId = media.MicrophoneAudioSource?.Id,
                    MicrophoneAudioSegmentId = media.MicrophoneAudioSource?.Segments.FirstOrDefault()?.Id,
                    MicrophoneAudioPath = TryGetContinuousPath(media.MicrophoneAudioSource),
                    MicrophoneAudioStartOffsetMs = GetLegacyOffsetMs(metadata.MicAudioStartOffsetTicks, metadata.ClockFrequency),
                },
            ];
        }

        throw new InvalidDataException(
            $"Segmented primary media requires a readable recording_runtime.json manifest: {sessionDir}");
    }

    private static IReadOnlyList<RecordingSessionSpanData> BuildRuntimeBackedSpans(
        RecordingRuntimeDocument runtime,
        ResolvedSessionMedia media,
        SessionMetadata metadata)
    {
        var sourcesById = media.Sources.ToDictionary(source => source.Id, StringComparer.OrdinalIgnoreCase);
        var spans = new List<RecordingSessionSpanData>(runtime.Spans.Count);

        for (int i = 0; i < runtime.Spans.Count; i++)
        {
            RecordingRuntimeSpanDocument runtimeSpan = runtime.Spans[i];
            RecordingRuntimeSpanDocument? nextSpan = i + 1 < runtime.Spans.Count ? runtime.Spans[i + 1] : null;

            if (!sourcesById.TryGetValue(runtimeSpan.PrimaryVideoSourceId, out ResolvedSessionMediaSource? primarySource))
            {
                throw new InvalidDataException(
                    $"Recording runtime span '{runtimeSpan.Id}' references unknown primary video source '{runtimeSpan.PrimaryVideoSourceId}'.");
            }

            ResolvedSessionMediaSegment primarySegment = ResolveRequiredSegment(
                primarySource,
                runtimeSpan.PrimaryVideoSegmentId,
                runtimeSpan.Id,
                "primary video");

            spans.Add(new RecordingSessionSpanData
            {
                Id = runtimeSpan.Id,
                StartOffsetMs = runtimeSpan.StartOffsetMs,
                DurationMs = runtimeSpan.DurationMs
                    ?? InferOpenSpanDurationMs(runtimeSpan, nextSpan, metadata.DurationMs),
                PrimaryVideoSourceId = primarySource.Id,
                PrimaryVideoSegmentId = primarySegment.Id,
                PrimaryVideoPath = primarySegment.FullPath,
                WebcamVideoSourceId = runtimeSpan.WebcamVideoSourceId,
                WebcamVideoSegmentId = runtimeSpan.WebcamVideoSegmentId,
                WebcamVideoPath = ResolveOptionalSegmentPath(
                    sourcesById,
                    runtimeSpan.WebcamVideoSourceId,
                    runtimeSpan.WebcamVideoSegmentId),
                WebcamStartOffsetMs = runtimeSpan.WebcamStartOffsetMs,
                SystemAudioSourceId = runtimeSpan.SystemAudioSourceId,
                SystemAudioSegmentId = runtimeSpan.SystemAudioSegmentId,
                SystemAudioPath = ResolveOptionalSegmentPath(
                    sourcesById,
                    runtimeSpan.SystemAudioSourceId,
                    runtimeSpan.SystemAudioSegmentId),
                SystemAudioStartOffsetMs = runtimeSpan.SystemAudioStartOffsetMs,
                MicrophoneAudioSourceId = runtimeSpan.MicrophoneAudioSourceId,
                MicrophoneAudioSegmentId = runtimeSpan.MicrophoneAudioSegmentId,
                MicrophoneAudioPath = ResolveOptionalSegmentPath(
                    sourcesById,
                    runtimeSpan.MicrophoneAudioSourceId,
                    runtimeSpan.MicrophoneAudioSegmentId),
                MicrophoneAudioStartOffsetMs = runtimeSpan.MicrophoneAudioStartOffsetMs,
            });
        }

        return spans;
    }

    private static ResolvedSessionMediaSegment ResolveRequiredSegment(
        ResolvedSessionMediaSource source,
        string? requestedSegmentId,
        string spanId,
        string roleLabel)
    {
        string? segmentId = requestedSegmentId;
        if (string.IsNullOrWhiteSpace(segmentId))
        {
            if (source.Segments.Count == 1)
                segmentId = source.Segments[0].Id;
            else
            {
                throw new InvalidDataException(
                    $"Recording runtime span '{spanId}' requires an explicit {roleLabel} segment id for source '{source.Id}'.");
            }
        }

        if (!source.TryGetSegment(segmentId, out ResolvedSessionMediaSegment? segment) || segment is null)
        {
            throw new InvalidDataException(
                $"Recording runtime span '{spanId}' references missing {roleLabel} segment '{segmentId}'.");
        }

        if (!segment.Exists)
        {
            throw new InvalidDataException(
                $"Recording runtime span '{spanId}' references {roleLabel} segment '{segmentId}' whose file is missing.");
        }

        return segment;
    }

    private static string? ResolveOptionalSegmentPath(
        IReadOnlyDictionary<string, ResolvedSessionMediaSource> sourcesById,
        string? sourceId,
        string? segmentId)
    {
        if (string.IsNullOrWhiteSpace(sourceId))
            return null;

        if (!sourcesById.TryGetValue(sourceId, out ResolvedSessionMediaSource? source))
            return null;

        string? resolvedSegmentId = segmentId;
        if (string.IsNullOrWhiteSpace(resolvedSegmentId))
        {
            if (source.Segments.Count != 1)
                return null;

            resolvedSegmentId = source.Segments[0].Id;
        }

        return source.TryGetSegment(resolvedSegmentId, out ResolvedSessionMediaSegment? segment)
               && segment is not null
               && segment.Exists
            ? segment.FullPath
            : null;
    }

    private static double? InferOpenSpanDurationMs(
        RecordingRuntimeSpanDocument span,
        RecordingRuntimeSpanDocument? nextSpan,
        double sessionDurationMs)
    {
        if (nextSpan is not null)
            return Math.Max(0, nextSpan.StartOffsetMs - span.StartOffsetMs);

        if (sessionDurationMs > span.StartOffsetMs)
            return sessionDurationMs - span.StartOffsetMs;

        return null;
    }

    private static double? GetLegacyOffsetMs(long offsetTicks, long clockFrequency)
    {
        if (offsetTicks <= 0 || clockFrequency <= 0)
            return null;

        return offsetTicks / (clockFrequency / 1000.0);
    }

    private static CursorPoint[] LoadCursorEvents(string sessionDir)
    {
        string path = Path.Combine(sessionDir, "cursor_events.json");
        if (!File.Exists(path)) return Array.Empty<CursorPoint>();

        try
        {
            var raw = JsonSerializer.Deserialize<CursorEventDto[]>(
                File.ReadAllText(path), JsonOptions)
                ?? Array.Empty<CursorEventDto>();

            return raw
                .Select(e => new CursorPoint(e.TimestampMs, e.X, e.Y, e.CursorType ?? "arrow"))
                .ToArray();
        }
        catch
        {
            return Array.Empty<CursorPoint>();
        }
    }

    private static ClickEventData[] LoadClickEvents(string sessionDir)
    {
        string path = Path.Combine(sessionDir, "click_events.json");
        if (!File.Exists(path)) return Array.Empty<ClickEventData>();

        try
        {
            var raw = JsonSerializer.Deserialize<ClickEventDto[]>(
                File.ReadAllText(path), JsonOptions)
                ?? Array.Empty<ClickEventDto>();

            return raw
                .Select(e => new ClickEventData(e.X, e.Y, e.Button ?? "left", e.IsDown, e.TimestampMs))
                .ToArray();
        }
        catch
        {
            return Array.Empty<ClickEventData>();
        }
    }

    private static KeyboardEventData[] LoadKeyboardEvents(string sessionDir)
    {
        string path = Path.Combine(sessionDir, "keyboard_events.json");
        if (!File.Exists(path)) return Array.Empty<KeyboardEventData>();

        try
        {
            var raw = JsonSerializer.Deserialize<KeyboardEventDto[]>(
                File.ReadAllText(path), JsonOptions)
                ?? Array.Empty<KeyboardEventDto>();

            return raw
                .Select(e => new KeyboardEventData(
                    e.KeyLabel ?? "", e.VkCode, e.IsDown,
                    e.Ctrl, e.Shift, e.Alt, e.Win, e.TimestampMs))
                .ToArray();
        }
        catch
        {
            return Array.Empty<KeyboardEventData>();
        }
    }

    // Internal DTOs matching SessionOutputWriter JSON format (camelCase)
    private sealed class CursorEventDto
    {
        public float X { get; set; }
        public float Y { get; set; }
        public string? CursorType { get; set; }
        public double TimestampMs { get; set; }
    }

    private sealed class ClickEventDto
    {
        public int X { get; set; }
        public int Y { get; set; }
        public string? Button { get; set; }
        public bool IsDown { get; set; }
        public double TimestampMs { get; set; }
    }

    private sealed class KeyboardEventDto
    {
        public string? KeyLabel { get; set; }
        public int VkCode { get; set; }
        public bool IsDown { get; set; }
        public bool Ctrl { get; set; }
        public bool Shift { get; set; }
        public bool Alt { get; set; }
        public bool Win { get; set; }
        public double TimestampMs { get; set; }
    }
}
