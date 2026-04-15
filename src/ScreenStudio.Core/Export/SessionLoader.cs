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
    public required SessionMetadata Metadata { get; init; }
    public required ExportSettings? InitialExportSettings { get; init; }
    public required RecordingRegionContract? RecordingRegion { get; init; }
    public required TimelineEditDocument TimelineEdits { get; set; }
    public required ManualZoomDocument ManualZoom { get; set; }
    public required WebcamLayoutDocument WebcamLayout { get; set; }
    public required CursorVisibilityDocument CursorVisibility { get; set; }
    public required SegmentVolumeDocument SegmentVolume { get; set; }
    public required CursorPoint[] CursorEvents { get; init; }
    public required ClickEventData[] ClickEvents { get; init; }
    public required KeyboardEventData[] KeyboardEvents { get; init; }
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

        string videoPath = Path.Combine(sessionDir, "screen.mp4");
        if (!File.Exists(videoPath))
            throw new FileNotFoundException(
                $"screen.mp4 not found in session directory: {sessionDir}", videoPath);

        string metaPath = Path.Combine(sessionDir, "session_metadata.json");
        if (!File.Exists(metaPath))
            throw new FileNotFoundException(
                $"session_metadata.json not found in session directory: {sessionDir}", metaPath);

        SessionMetadata metadata = JsonSerializer.Deserialize<SessionMetadata>(
            File.ReadAllText(metaPath), JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize session_metadata.json");

        // Optional audio
        string? systemAudioPath = TryGetFile(sessionDir, "system_audio.wav");
        string? micAudioPath    = TryGetFile(sessionDir, "mic_audio.wav");
        string? webcamVideoPath = TryGetFile(sessionDir, "webcam.mp4");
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
            ScreenVideoPath = videoPath,
            SystemAudioPath = systemAudioPath,
            MicAudioPath    = micAudioPath,
            WebcamVideoPath = webcamVideoPath,
            Metadata        = metadata,
            InitialExportSettings = projectSettings?.InitialExportSettings.Clone(),
            RecordingRegion = projectSettings?.RecordingRegion?.Clone(),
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

    private static string? TryGetFile(string dir, string filename)
    {
        string path = Path.Combine(dir, filename);
        return File.Exists(path) ? path : null;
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
