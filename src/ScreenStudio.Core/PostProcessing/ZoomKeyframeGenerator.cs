using System.Text.Json;
using System.Text.Json.Serialization;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.PostProcessing;

/// <summary>Deserialized click event from JSON (millisecond timestamps).</summary>
public readonly record struct ClickEventData(
    int X, int Y, string Button, bool IsDown, double TimestampMs);

/// <summary>
/// Generates zoom keyframes from click events.
/// Each click triggers: ease-in → hold → ease-out zoom cycle.
/// Overlapping cycles are merged into a single extended zoom region.
/// </summary>
public sealed class ZoomKeyframeGenerator
{
    private readonly List<ZoomWindow> _windows;
    private readonly ExportSettings _settings;
    private readonly int _sourceWidth;
    private readonly int _sourceHeight;

    /// <summary>
    /// Represents a single merged zoom animation window.
    /// </summary>
    private sealed class ZoomWindow
    {
        public double WindowStart;   // ms: when ease-in begins
        public double EaseInEnd;     // ms: when full zoom is reached (end of ease-in)
        public double HoldEnd;       // ms: when hold period ends / ease-out begins
        public double WindowEnd;     // ms: when ease-out completes (back to scale=1)

        // Click positions that define focus during this window, sorted by time
        public List<(double TimestampMs, float X, float Y)> FocusPoints = new();
    }

    public ZoomKeyframeGenerator(
        IReadOnlyList<ClickEventData> clicks,
        ExportSettings settings,
        CursorSmoother cursorSmoother,
        int sourceWidth = 1920,
        int sourceHeight = 1080)
    {
        _settings = settings;
        _sourceWidth = sourceWidth;
        _sourceHeight = sourceHeight;
        _windows = BuildWindows(clicks, settings, cursorSmoother);
    }

    /// <summary>
    /// Returns the zoom state at the given timestamp.
    /// During no-zoom periods, returns ZoomState with scale=1.0.
    /// </summary>
    public ZoomState GetZoomState(double timestampMs)
    {
        if (!_settings.ZoomEnabled || _windows.Count == 0)
            return new ZoomState(_sourceWidth / 2f, _sourceHeight / 2f, 1.0f);

        // Binary search for the window that contains this timestamp
        foreach (var window in _windows)
        {
            if (timestampMs < window.WindowStart || timestampMs > window.WindowEnd)
                continue;

            float scale;
            float transitionMs = _settings.ZoomTransitionDurationMs;
            float zoomLevel = _settings.ZoomLevel;

            if (timestampMs < window.EaseInEnd)
            {
                // Ease-in phase
                float t = transitionMs > 0
                    ? (float)((timestampMs - window.WindowStart) / transitionMs)
                    : 1f;
                t = Math.Clamp(t, 0f, 1f);
                scale = 1f + (zoomLevel - 1f) * EasingFunctions.CubicEaseInOut(t);
            }
            else if (timestampMs < window.HoldEnd)
            {
                // Hold phase: full zoom
                scale = zoomLevel;
            }
            else
            {
                // Ease-out phase
                float t = transitionMs > 0
                    ? (float)((timestampMs - window.HoldEnd) / transitionMs)
                    : 1f;
                t = Math.Clamp(t, 0f, 1f);
                scale = zoomLevel + (1f - zoomLevel) * EasingFunctions.CubicEaseInOut(t);
            }

            // Determine focus point at this timestamp
            (float focusX, float focusY) = InterpolateFocus(window, timestampMs);
            return new ZoomState(focusX, focusY, scale);
        }

        return new ZoomState(_sourceWidth / 2f, _sourceHeight / 2f, 1.0f);
    }

    private static (float X, float Y) InterpolateFocus(ZoomWindow window, double timestampMs)
    {
        var points = window.FocusPoints;

        if (points.Count == 0) return (0, 0);
        if (points.Count == 1) return (points[0].X, points[0].Y);

        // Clamp to range
        if (timestampMs <= points[0].TimestampMs) return (points[0].X, points[0].Y);
        if (timestampMs >= points[^1].TimestampMs) return (points[^1].X, points[^1].Y);

        // Linear interpolation between surrounding focus points
        for (int i = 0; i < points.Count - 1; i++)
        {
            if (timestampMs >= points[i].TimestampMs && timestampMs <= points[i + 1].TimestampMs)
            {
                double seg = points[i + 1].TimestampMs - points[i].TimestampMs;
                float t = seg > 0 ? (float)((timestampMs - points[i].TimestampMs) / seg) : 0f;
                float x = points[i].X + (points[i + 1].X - points[i].X) * t;
                float y = points[i].Y + (points[i + 1].Y - points[i].Y) * t;
                return (x, y);
            }
        }

        return (points[^1].X, points[^1].Y);
    }

    private static List<ZoomWindow> BuildWindows(
        IReadOnlyList<ClickEventData> clicks,
        ExportSettings settings,
        CursorSmoother cursorSmoother)
    {
        if (!settings.ZoomEnabled || clicks.Count == 0)
            return new List<ZoomWindow>();

        float transitionMs = settings.ZoomTransitionDurationMs;
        float holdMs = settings.ZoomHoldDurationMs;

        // Filter to press-down events only
        var pressEvents = clicks
            .Where(c => c.IsDown)
            .OrderBy(c => c.TimestampMs)
            .ToList();

        if (pressEvents.Count == 0)
            return new List<ZoomWindow>();

        // Build initial windows, one per click
        var rawWindows = pressEvents.Select(click =>
        {
            double windowStart = click.TimestampMs - transitionMs;
            double easeInEnd = click.TimestampMs;
            double holdEnd = click.TimestampMs + holdMs;
            double windowEnd = click.TimestampMs + holdMs + transitionMs;

            return new ZoomWindow
            {
                WindowStart = windowStart,
                EaseInEnd = easeInEnd,
                HoldEnd = holdEnd,
                WindowEnd = windowEnd,
                FocusPoints = new List<(double TimestampMs, float X, float Y)>
                {
                    (click.TimestampMs, click.X, click.Y)
                }
            };
        }).ToList();

        // Merge overlapping windows
        var merged = new List<ZoomWindow>();
        var current = rawWindows[0];

        for (int i = 1; i < rawWindows.Count; i++)
        {
            var next = rawWindows[i];
            if (next.WindowStart <= current.WindowEnd)
            {
                // Overlapping: merge into current
                current.HoldEnd = Math.Max(current.HoldEnd, next.HoldEnd);
                current.WindowEnd = current.HoldEnd + transitionMs;
                // Keep EaseInEnd as the earlier one
                // Add the new click's focus point
                current.FocusPoints.AddRange(next.FocusPoints);
            }
            else
            {
                merged.Add(current);
                current = next;
            }
        }
        merged.Add(current);

        return merged;
    }

    public static ZoomKeyframeGenerator LoadFromFile(
        string clickEventsJsonPath,
        ExportSettings settings,
        CursorSmoother cursorSmoother,
        int sourceWidth = 1920,
        int sourceHeight = 1080)
    {
        ClickEventData[] clicks = Array.Empty<ClickEventData>();

        if (File.Exists(clickEventsJsonPath))
        {
            string json = File.ReadAllText(clickEventsJsonPath);
            var rawClicks = JsonSerializer.Deserialize<ClickEventJson[]>(json, JsonOptions)
                            ?? Array.Empty<ClickEventJson>();

            clicks = rawClicks
                .Select(c => new ClickEventData(c.X, c.Y, c.Button ?? "left", c.IsDown, c.TimestampMs))
                .ToArray();
        }

        return new ZoomKeyframeGenerator(clicks, settings, cursorSmoother, sourceWidth, sourceHeight);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private sealed class ClickEventJson
    {
        public int X { get; set; }
        public int Y { get; set; }
        public string? Button { get; set; }
        [JsonPropertyName("isDown")]
        public bool IsDown { get; set; }
        [JsonPropertyName("timestampMs")]
        public double TimestampMs { get; set; }
    }
}
