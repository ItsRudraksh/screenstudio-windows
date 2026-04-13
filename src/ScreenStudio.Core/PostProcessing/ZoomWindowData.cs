using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.PostProcessing;

internal readonly record struct ZoomFocusPoint(double TimestampMs, float X, float Y);

internal sealed class ZoomWindowData
{
    public double WindowStart { get; set; }
    public double EaseInEnd { get; set; }
    public double HoldEnd { get; set; }
    public double WindowEnd { get; set; }
    public float ZoomLevel { get; set; }
    public ZoomAnimationStyle AnimationStyle { get; set; } = ZoomAnimationStyle.Smooth;
    public List<ZoomFocusPoint> FocusPoints { get; set; } = [];

    public static ZoomWindowData CreateFromActiveSpan(
        double windowStart,
        double windowEnd,
        double transitionMs,
        float zoomLevel,
        IEnumerable<ZoomFocusPoint> focusPoints)
    {
        if (windowEnd <= windowStart)
            throw new InvalidDataException("Zoom window end must be greater than its start.");

        var orderedFocusPoints = focusPoints
            .OrderBy(point => point.TimestampMs)
            .ToList();
        if (orderedFocusPoints.Count == 0)
            throw new InvalidDataException("Zoom window must contain at least one focus point.");

        double clampedTransitionMs = Math.Max(0, transitionMs);
        double durationMs = windowEnd - windowStart;
        double easeInEnd;
        double holdEnd;

        if (clampedTransitionMs <= 0)
        {
            easeInEnd = windowStart;
            holdEnd = windowEnd;
        }
        else if (durationMs <= clampedTransitionMs * 2)
        {
            double midpoint = windowStart + durationMs / 2.0;
            easeInEnd = midpoint;
            holdEnd = midpoint;
        }
        else
        {
            easeInEnd = windowStart + clampedTransitionMs;
            holdEnd = windowEnd - clampedTransitionMs;
        }

        return new ZoomWindowData
        {
            WindowStart = windowStart,
            EaseInEnd = easeInEnd,
            HoldEnd = holdEnd,
            WindowEnd = windowEnd,
            ZoomLevel = zoomLevel,
            AnimationStyle = ZoomAnimationStyle.Smooth,
            FocusPoints = orderedFocusPoints,
        };
    }
}
