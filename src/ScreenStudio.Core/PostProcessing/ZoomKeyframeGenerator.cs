using System.Text.Json;
using System.Text.Json.Serialization;
using ScreenStudio.Core.Editing;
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
    private readonly List<ZoomWindowData> _autoWindows;
    private readonly List<ZoomWindowData> _manualWindows;
    private readonly ExportSettings _settings;
    private readonly int _sourceWidth;
    private readonly int _sourceHeight;

    public ZoomKeyframeGenerator(
        IReadOnlyList<ClickEventData> clicks,
        ExportSettings settings,
        CursorSmoother cursorSmoother,
        int sourceWidth = 1920,
        int sourceHeight = 1080)
        : this(clicks, null, settings, cursorSmoother, null, sourceWidth, sourceHeight)
    {
    }

    public ZoomKeyframeGenerator(
        IReadOnlyList<ClickEventData> clicks,
        ManualZoomDocument? manualZoom,
        ExportSettings settings,
        CursorSmoother cursorSmoother,
        TimelineMapper? timelineMapper,
        int sourceWidth = 1920,
        int sourceHeight = 1080)
    {
        _settings = settings;
        _sourceWidth = sourceWidth;
        _sourceHeight = sourceHeight;
        _autoWindows = BuildAutoWindows(clicks, settings, timelineMapper);
        _manualWindows = manualZoom is null
            ? []
            : ManualZoomWindowCompiler.Compile(manualZoom, settings, sourceWidth, sourceHeight);
    }

    /// <summary>
    /// Returns the zoom state at the given timeline timestamp.
    /// During no-zoom periods, returns ZoomState with scale=1.0.
    /// </summary>
    public ZoomState GetZoomState(double timestampMs)
    {
        if (!_settings.ZoomEnabled || (_autoWindows.Count == 0 && _manualWindows.Count == 0))
            return new ZoomState(_sourceWidth / 2f, _sourceHeight / 2f, 1.0f);

        var window = FindActiveWindow(_manualWindows, timestampMs)
            ?? FindActiveWindow(_autoWindows, timestampMs);
        if (window is null)
            return new ZoomState(_sourceWidth / 2f, _sourceHeight / 2f, 1.0f);

        float scale = ResolveScale(window, timestampMs);
        (float focusX, float focusY) = InterpolateFocus(window, timestampMs);
        return new ZoomState(focusX, focusY, scale);
    }

    private static ZoomWindowData? FindActiveWindow(IReadOnlyList<ZoomWindowData> windows, double timestampMs)
    {
        foreach (var window in windows)
        {
            if (timestampMs >= window.WindowStart && timestampMs <= window.WindowEnd)
                return window;
        }

        return null;
    }

    private static float ResolveScale(ZoomWindowData window, double timestampMs)
    {
        if (timestampMs < window.EaseInEnd)
        {
            double easeInDurationMs = window.EaseInEnd - window.WindowStart;
            float t = easeInDurationMs > 0
                ? (float)((timestampMs - window.WindowStart) / easeInDurationMs)
                : 1f;
            t = Math.Clamp(t, 0f, 1f);
            return 1f + (window.ZoomLevel - 1f) * EvaluateZoomCurve(window.AnimationStyle, t, entering: true);
        }

        if (timestampMs < window.HoldEnd)
            return window.ZoomLevel;

        double easeOutDurationMs = window.WindowEnd - window.HoldEnd;
        float outT = easeOutDurationMs > 0
            ? (float)((timestampMs - window.HoldEnd) / easeOutDurationMs)
            : 1f;
        outT = Math.Clamp(outT, 0f, 1f);
        return window.ZoomLevel + (1f - window.ZoomLevel) * EvaluateZoomCurve(window.AnimationStyle, outT, entering: false);
    }

    internal static float EvaluateZoomCurve(ZoomAnimationStyle style, float t, bool entering)
    {
        t = Math.Clamp(t, 0f, 1f);

        return style switch
        {
            ZoomAnimationStyle.Snappy when entering => EasingFunctions.CubicEaseOut(t),
            ZoomAnimationStyle.Snappy => EasingFunctions.CubicEaseIn(t),
            _ => EasingFunctions.CubicEaseInOut(t),
        };
    }

    internal static double ResolveTransitionDurationMs(ExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.ZoomAnimationStyle == ZoomAnimationStyle.Instant)
            return 0d;

        double multiplier = settings.ZoomAnimationSpeedPreset switch
        {
            ZoomAnimationSpeedPreset.Fast => 0.6d,
            ZoomAnimationSpeedPreset.Slow => 1.4d,
            _ => 1.0d,
        };

        return Math.Max(0d, settings.ZoomTransitionDurationMs * multiplier);
    }

    private static (float X, float Y) InterpolateFocus(ZoomWindowData window, double timestampMs)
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

    internal static List<ZoomWindowData> BuildAutoWindows(
        IReadOnlyList<ClickEventData> clicks,
        ExportSettings settings,
        TimelineMapper? timelineMapper)
    {
        if (!settings.ZoomEnabled || clicks.Count == 0)
            return [];

        double transitionMs = ResolveTransitionDurationMs(settings);
        float holdMs = settings.ZoomHoldDurationMs;

        // Filter to press-down events only
        var pressEvents = clicks
            .Where(c => c.IsDown)
            .OrderBy(c => c.TimestampMs)
            .ToList();

        if (pressEvents.Count == 0)
            return [];

        // Build initial windows, one per click
        var rawWindows = pressEvents
            .Select(click =>
        {
            double clickTimelineMs = click.TimestampMs;
            if (timelineMapper is not null
                && !timelineMapper.TryMapSourceToEdited(click.TimestampMs, out clickTimelineMs))
            {
                return null;
            }

            return new ZoomWindowData
            {
                WindowStart = clickTimelineMs - transitionMs,
                EaseInEnd = clickTimelineMs,
                HoldEnd = clickTimelineMs + holdMs,
                WindowEnd = clickTimelineMs + holdMs + transitionMs,
                ZoomLevel = settings.ZoomLevel,
                AnimationStyle = settings.ZoomAnimationStyle,
                FocusPoints =
                [
                    new ZoomFocusPoint(clickTimelineMs, click.X, click.Y)
                ],
            };
        })
            .Where(window => window is not null)
            .Select(window => window!)
            .ToList();

        if (rawWindows.Count == 0)
            return [];

        // Merge overlapping windows
        var merged = new List<ZoomWindowData>();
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
                current.FocusPoints = current.FocusPoints.OrderBy(point => point.TimestampMs).ToList();
                merged.Add(current);
                current = next;
            }
        }
        current.FocusPoints = current.FocusPoints.OrderBy(point => point.TimestampMs).ToList();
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
