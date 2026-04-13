using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScreenStudio.Core.PostProcessing;

public readonly record struct CursorPoint(double TimestampMs, float X, float Y, string CursorType);

/// <summary>
/// Smooths cursor motion using Catmull-Rom spline interpolation.
/// Thread-safe: immutable after construction.
/// </summary>
public sealed class CursorSmoother
{
    private readonly CursorPoint[] _points;  // sorted by timestamp
    private readonly bool _enabled;
    private readonly float _tension;

    public CursorSmoother(CursorPoint[] points, float tension = 0.5f, bool enabled = true)
    {
        _points = points.OrderBy(p => p.TimestampMs).ToArray();
        _enabled = enabled;
        _tension = Math.Clamp(tension, 0f, 1f);
    }

    /// <summary>
    /// Returns the smoothed cursor position at the given timestamp.
    /// Uses binary search + Catmull-Rom interpolation.
    /// </summary>
    public (float X, float Y, string CursorType) GetPosition(double timestampMs)
    {
        if (_points.Length == 0)
            return (0, 0, "arrow");

        if (_points.Length == 1)
            return (_points[0].X, _points[0].Y, _points[0].CursorType);

        // Clamp to range
        if (timestampMs <= _points[0].TimestampMs)
            return (_points[0].X, _points[0].Y, _points[0].CursorType);
        if (timestampMs >= _points[^1].TimestampMs)
            return (_points[^1].X, _points[^1].Y, _points[^1].CursorType);

        if (!_enabled)
            return GetRawPosition(timestampMs);

        // Binary search for the segment containing timestampMs
        int lo = 0, hi = _points.Length - 2;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (_points[mid].TimestampMs <= timestampMs)
                lo = mid;
            else
                hi = mid - 1;
        }

        // lo is the index of P₁, lo+1 is P₂
        int i1 = lo;
        int i2 = lo + 1;

        // Edge-duplicate for P₀ and P₃
        int i0 = Math.Max(0, i1 - 1);
        int i3 = Math.Min(_points.Length - 1, i2 + 1);

        var p0 = _points[i0];
        var p1 = _points[i1];
        var p2 = _points[i2];
        var p3 = _points[i3];

        // Compute t ∈ [0, 1] within the segment
        double segDuration = p2.TimestampMs - p1.TimestampMs;
        float t = segDuration > 0
            ? (float)((timestampMs - p1.TimestampMs) / segDuration)
            : 0f;

        float x = CatmullRom(p0.X, p1.X, p2.X, p3.X, t);
        float y = CatmullRom(p0.Y, p1.Y, p2.Y, p3.Y, t);

        // Cursor type: use p1's type (the "current" segment start)
        string cursorType = p1.CursorType ?? "arrow";

        return (x, y, cursorType);
    }

    private (float X, float Y, string CursorType) GetRawPosition(double timestampMs)
    {
        int lo = 0;
        int hi = _points.Length - 1;
        int result = 0;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) / 2);
            if (_points[mid].TimestampMs <= timestampMs)
            {
                result = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        CursorPoint point = _points[result];
        return (point.X, point.Y, point.CursorType ?? "arrow");
    }

    /// <summary>
    /// Catmull-Rom interpolation for a single axis.
    /// The tension parameter scales the tangent magnitude:
    ///   tangentScale = 1.0 - tension → tension=0 → full tangents (linear feel)
    ///                                   tension=1 → zero tangents (very smooth)
    /// </summary>
    private float CatmullRom(float p0, float p1, float p2, float p3, float t)
    {
        float tangentScale = 1f - _tension;

        // Standard Catmull-Rom formula (α = 0.5, centripetal)
        float t2 = t * t;
        float t3 = t2 * t;

        return 0.5f * tangentScale * (
            (2f * p1)
            + (-p0 + p2) * t
            + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2
            + (-p0 + 3f * p1 - 3f * p2 + p3) * t3)
            + (1f - tangentScale) * (p1 + (p2 - p1) * t);  // blend with linear for tension=1
    }

    /// <summary>
    /// Loads cursor_events.json and constructs a CursorSmoother.
    /// </summary>
    public static CursorSmoother LoadFromFile(string cursorEventsJsonPath, float tension = 0.5f, bool enabled = true)
    {
        if (!File.Exists(cursorEventsJsonPath))
            return new CursorSmoother(Array.Empty<CursorPoint>(), tension, enabled);

        string json = File.ReadAllText(cursorEventsJsonPath);
        var rawPoints = JsonSerializer.Deserialize<CursorEventJson[]>(json, JsonOptions)
                        ?? Array.Empty<CursorEventJson>();

        var points = rawPoints
            .Select(p => new CursorPoint(p.TimestampMs, p.X, p.Y, p.CursorType ?? "arrow"))
            .ToArray();

        return new CursorSmoother(points, tension, enabled);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    // Internal DTO matching the JSON written by SessionOutputWriter
    private sealed class CursorEventJson
    {
        public float X { get; set; }
        public float Y { get; set; }
        [JsonPropertyName("cursorType")]
        public string? CursorType { get; set; }
        [JsonPropertyName("timestampMs")]
        public double TimestampMs { get; set; }
    }
}
