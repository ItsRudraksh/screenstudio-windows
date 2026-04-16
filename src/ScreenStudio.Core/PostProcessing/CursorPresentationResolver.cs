using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.PostProcessing;

/// <summary>
/// Resolves cursor position, type, and visibility at an arbitrary timestamp.
/// Uses raw cursor samples for activity detection and the smoothed cursor path for rendering.
/// </summary>
public sealed class CursorPresentationResolver
{
    private const float MovementEpsilonPx = 1.5f;

    private readonly CursorPoint[] _rawPoints;
    private readonly CursorSmoother _smoother;
    private readonly ExportSettings _settings;
    private readonly double[] _activityTimestampsMs;
    private readonly float[] _entryOpacities;
    private readonly CursorVisibilityTimelineResolver? _cursorVisibilityResolver;

    public CursorPresentationResolver(
        IReadOnlyList<CursorPoint> rawPoints,
        CursorSmoother smoother,
        ExportSettings settings,
        CursorVisibilityTimelineResolver? cursorVisibilityResolver = null)
    {
        _rawPoints = rawPoints.OrderBy(p => p.TimestampMs).ToArray();
        _smoother = smoother;
        _settings = settings;
        _cursorVisibilityResolver = cursorVisibilityResolver;

        _activityTimestampsMs = BuildActivityTimeline(_rawPoints);
        _entryOpacities = BuildEntryOpacities(_activityTimestampsMs);
    }

    public CursorPresentationState Resolve(double timestampMs)
        => Resolve(timestampMs, editedTimestampMs: null);

    public CursorPresentationState Resolve(double timestampMs, double? editedTimestampMs)
    {
        var (sourceX, sourceY, _) = _smoother.GetPosition(timestampMs);
        string cursorType = GetCursorTypeAt(timestampMs);

        CursorPresentationState state = ResolveBaseState(timestampMs, sourceX, sourceY, cursorType);
        return ApplyEditedVisibilityPolicy(state, editedTimestampMs);
    }

    private CursorPresentationState ResolveBaseState(
        double timestampMs,
        float sourceX,
        float sourceY,
        string cursorType)
    {
        if (_rawPoints.Length == 0)
            return new CursorPresentationState(sourceX, sourceY, cursorType, 0f, false);

        if (!_settings.CursorIdleHideEnabled || _activityTimestampsMs.Length == 0)
            return new CursorPresentationState(sourceX, sourceY, cursorType, 1f, true);

        int activityIndex = FindLastIndexAtOrBefore(_activityTimestampsMs, timestampMs);
        if (activityIndex < 0)
            return new CursorPresentationState(sourceX, sourceY, cursorType, 1f, true);

        float opacity = EvaluateOpacityForActivity(activityIndex, timestampMs);
        bool isVisible = opacity > 0.001f;
        return new CursorPresentationState(sourceX, sourceY, cursorType, opacity, isVisible);
    }

    private CursorPresentationState ApplyEditedVisibilityPolicy(
        CursorPresentationState state,
        double? editedTimestampMs)
    {
        if (_cursorVisibilityResolver is null || !editedTimestampMs.HasValue)
            return state;

        if (_cursorVisibilityResolver.IsHidden(editedTimestampMs.Value))
            return new CursorPresentationState(state.SourceX, state.SourceY, state.CursorType, 0f, false);

        if (!state.IsVisible || state.Opacity <= 0.001f)
            return state;

        int fadeDurationMs = Math.Max(0, _settings.CursorIdleFadeInMs);
        if (!_cursorVisibilityResolver.TryGetExitFadeProgress(editedTimestampMs.Value, fadeDurationMs, out float progress))
            return state;

        float opacity = state.Opacity * progress;
        bool isVisible = opacity > 0.001f;
        return new CursorPresentationState(state.SourceX, state.SourceY, state.CursorType, opacity, isVisible);
    }

    private string GetCursorTypeAt(double timestampMs)
    {
        int rawIndex = FindLastRawPointAtOrBefore(timestampMs);
        if (rawIndex < 0)
            return "arrow";

        return string.IsNullOrWhiteSpace(_rawPoints[rawIndex].CursorType)
            ? "arrow"
            : _rawPoints[rawIndex].CursorType;
    }

    private int FindLastRawPointAtOrBefore(double timestampMs)
    {
        if (_rawPoints.Length == 0)
            return -1;

        int lo = 0;
        int hi = _rawPoints.Length - 1;
        int result = -1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) / 2);
            if (_rawPoints[mid].TimestampMs <= timestampMs)
            {
                result = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return result;
    }

    private static int FindLastIndexAtOrBefore(double[] values, double target)
    {
        int lo = 0;
        int hi = values.Length - 1;
        int result = -1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) / 2);
            if (values[mid] <= target)
            {
                result = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return result;
    }

    private double[] BuildActivityTimeline(CursorPoint[] points)
    {
        if (points.Length == 0)
            return Array.Empty<double>();

        var timestamps = new List<double>(points.Length) { points[0].TimestampMs };
        for (int i = 1; i < points.Length; i++)
        {
            CursorPoint previous = points[i - 1];
            CursorPoint current = points[i];

            float dx = current.X - previous.X;
            float dy = current.Y - previous.Y;
            float distance = MathF.Sqrt((dx * dx) + (dy * dy));
            bool moved = distance > MovementEpsilonPx;
            bool typeChanged = !string.Equals(
                previous.CursorType,
                current.CursorType,
                StringComparison.OrdinalIgnoreCase);

            if (moved || typeChanged)
            {
                timestamps.Add(current.TimestampMs);
            }
        }

        return timestamps.ToArray();
    }

    private float[] BuildEntryOpacities(double[] activityTimestampsMs)
    {
        if (activityTimestampsMs.Length == 0)
            return Array.Empty<float>();

        var opacities = new float[activityTimestampsMs.Length];
        opacities[0] = 1f;

        for (int i = 1; i < activityTimestampsMs.Length; i++)
        {
            opacities[i] = EvaluateOpacityAtTime(
                activityTimestampsMs[i],
                activityTimestampsMs[i - 1],
                opacities[i - 1]);
        }

        return opacities;
    }

    private float EvaluateOpacityForActivity(int activityIndex, double timestampMs)
        => EvaluateOpacityAtTime(timestampMs, _activityTimestampsMs[activityIndex], _entryOpacities[activityIndex]);

    private float EvaluateOpacityAtTime(double timestampMs, double activityTimestampMs, float entryOpacity)
    {
        int fadeInMs = Math.Max(0, _settings.CursorIdleFadeInMs);
        int idleDelayMs = Math.Max(0, _settings.CursorIdleDelayMs);
        int fadeOutMs = Math.Max(0, _settings.CursorIdleFadeOutMs);

        if (fadeInMs > 0 && timestampMs < activityTimestampMs + fadeInMs)
        {
            float t = (float)((timestampMs - activityTimestampMs) / fadeInMs);
            t = Math.Clamp(t, 0f, 1f);
            return entryOpacity + ((1f - entryOpacity) * EasingFunctions.CubicEaseInOut(t));
        }

        double fadeOutStartMs = activityTimestampMs + idleDelayMs;
        if (timestampMs < fadeOutStartMs)
            return 1f;

        if (fadeOutMs <= 0)
            return 0f;

        double fadeOutEndMs = fadeOutStartMs + fadeOutMs;
        if (timestampMs >= fadeOutEndMs)
            return 0f;

        float fadeT = (float)((timestampMs - fadeOutStartMs) / fadeOutMs);
        fadeT = Math.Clamp(fadeT, 0f, 1f);
        return 1f - EasingFunctions.CubicEaseInOut(fadeT);
    }
}
