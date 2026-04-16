using System.Diagnostics;
using System.Text.Json;
using ScreenStudio.Core.Clock;
using ScreenStudio.Core.Cursor;

namespace ScreenStudio.Core.Session;

/// <summary>
/// Writes session output files: cursor_events.json, click_events.json, session_metadata.json.
/// </summary>
public sealed class SessionOutputWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public void WriteCursorEvents(
        string path,
        IReadOnlyCollection<CursorSample> samples,
        HighResolutionClock clock)
    {
        double freqMs = Stopwatch.Frequency / 1000.0;

        var events = samples
            .OrderBy(s => s.TimestampTicks)
            .Select(s => new
            {
                x           = s.X,
                y           = s.Y,
                cursorType  = s.CursorType,
                timestampMs = s.TimestampTicks / freqMs,
            })
            .ToArray();

        File.WriteAllText(path, JsonSerializer.Serialize(events, JsonOptions));
    }

    public void WriteClickEvents(
        string path,
        IReadOnlyCollection<ClickEvent> events,
        HighResolutionClock clock)
    {
        double freqMs = Stopwatch.Frequency / 1000.0;

        var clicks = events
            .OrderBy(e => e.TimestampTicks)
            .Select(e => new
            {
                x           = e.X,
                y           = e.Y,
                button      = e.Button.ToString().ToLowerInvariant(),
                isDown      = e.IsDown,
                timestampMs = e.TimestampTicks / freqMs,
            })
            .ToArray();

        File.WriteAllText(path, JsonSerializer.Serialize(clicks, JsonOptions));
    }

    public void WriteKeyboardEvents(
        string path,
        IReadOnlyCollection<KeyboardEvent> events,
        HighResolutionClock clock)
    {
        double freqMs = Stopwatch.Frequency / 1000.0;

        var data = events
            .OrderBy(e => e.TimestampTicks)
            .Select(e => new
            {
                keyLabel    = e.KeyLabel,
                vkCode      = e.VkCode,
                isDown      = e.IsDown,
                ctrl        = e.Ctrl,
                shift       = e.Shift,
                alt         = e.Alt,
                win         = e.Win,
                timestampMs = e.TimestampTicks / freqMs,
            })
            .ToArray();

        File.WriteAllText(path, JsonSerializer.Serialize(data, JsonOptions));
    }

    public void WriteSessionMetadata(string path, SessionMetadata metadata)
    {
        File.WriteAllText(path, JsonSerializer.Serialize(metadata, JsonOptions));
    }

    public void WriteSessionCapabilities(string path, SessionCapabilitiesDocument capabilities)
    {
        File.WriteAllText(path, JsonSerializer.Serialize(capabilities, JsonOptions));
    }

    public void WriteMediaSources(string path, SessionMediaSourcesDocument mediaSources)
    {
        File.WriteAllText(path, JsonSerializer.Serialize(mediaSources, JsonOptions));
    }

    public void WriteRecordingRuntime(string path, RecordingRuntimeDocument runtime)
    {
        File.WriteAllText(path, JsonSerializer.Serialize(runtime, JsonOptions));
    }
}
