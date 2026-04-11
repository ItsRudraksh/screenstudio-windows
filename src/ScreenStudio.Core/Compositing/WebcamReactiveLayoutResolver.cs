using SkiaSharp;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.PostProcessing;

namespace ScreenStudio.Core.Compositing;

public sealed class WebcamReactiveLayoutResolver
{
    private readonly ExportSettings _settings;

    public WebcamReactiveLayoutResolver(ExportSettings settings)
    {
        _settings = settings;
    }

    public WebcamReactiveLayoutState Resolve(
        SKRect baseRect,
        SKPoint? visibleCursorPoint,
        float cursorOpacity)
    {
        if (!_settings.WebcamReactivePipEnabled || visibleCursorPoint is null || cursorOpacity <= 0.001f)
        {
            return new WebcamReactiveLayoutState(baseRect, 1f, 0f);
        }

        float influenceMargin = Math.Max(0, _settings.WebcamReactiveInfluenceMarginPx);
        var influenceRect = Inflate(baseRect, influenceMargin, influenceMargin);
        SKPoint cursor = visibleCursorPoint.Value;
        if (!influenceRect.Contains(cursor.X, cursor.Y))
        {
            return new WebcamReactiveLayoutState(baseRect, 1f, 0f);
        }

        float distanceToBase = DistanceToRect(baseRect, cursor);
        float retreatFactor = influenceMargin <= 0f
            ? 1f
            : 1f - Math.Clamp(distanceToBase / influenceMargin, 0f, 1f);
        retreatFactor = EasingFunctions.CubicEaseInOut(retreatFactor);

        if (retreatFactor <= 0f)
        {
            return new WebcamReactiveLayoutState(baseRect, 1f, 0f);
        }

        SKPoint direction = GetRetreatDirection(baseRect, cursor, _settings.WebcamPosition);
        float maxOffset = Math.Max(0, _settings.WebcamReactiveMaxOffsetPx);
        float offsetX = direction.X * maxOffset * retreatFactor;
        float offsetY = direction.Y * maxOffset * retreatFactor;
        float scale = 1f - (retreatFactor * (1f - _settings.WebcamReactiveMinScale));
        scale = Math.Clamp(scale, _settings.WebcamReactiveMinScale, 1f);

        SKRect movedRect = Translate(baseRect, offsetX, offsetY);
        SKRect scaledRect = ScaleAroundCenter(movedRect, scale);
        return new WebcamReactiveLayoutState(scaledRect, scale, retreatFactor);
    }

    private static SKPoint GetRetreatDirection(SKRect baseRect, SKPoint cursor, WebcamPosition anchor)
    {
        _ = baseRect;
        _ = cursor;

        return anchor switch
        {
            WebcamPosition.BottomLeft => Normalize(new SKPoint(1f, -1f)),
            WebcamPosition.BottomRight => Normalize(new SKPoint(-1f, -1f)),
            WebcamPosition.TopLeft => Normalize(new SKPoint(1f, 1f)),
            _ => Normalize(new SKPoint(-1f, 1f)),
        };
    }

    private static SKPoint Normalize(SKPoint point)
    {
        float magnitude = MathF.Sqrt((point.X * point.X) + (point.Y * point.Y));
        return magnitude <= 0.001f
            ? new SKPoint(0f, 0f)
            : new SKPoint(point.X / magnitude, point.Y / magnitude);
    }

    private static float DistanceToRect(SKRect rect, SKPoint point)
    {
        float dx = MathF.Max(MathF.Max(rect.Left - point.X, 0f), point.X - rect.Right);
        float dy = MathF.Max(MathF.Max(rect.Top - point.Y, 0f), point.Y - rect.Bottom);
        return MathF.Sqrt((dx * dx) + (dy * dy));
    }

    private static SKRect Inflate(SKRect rect, float dx, float dy)
        => new(rect.Left - dx, rect.Top - dy, rect.Right + dx, rect.Bottom + dy);

    private static SKRect Translate(SKRect rect, float dx, float dy)
        => new(rect.Left + dx, rect.Top + dy, rect.Right + dx, rect.Bottom + dy);

    private static SKRect ScaleAroundCenter(SKRect rect, float scale)
    {
        float halfWidth = rect.Width * scale * 0.5f;
        float halfHeight = rect.Height * scale * 0.5f;
        return new SKRect(
            rect.MidX - halfWidth,
            rect.MidY - halfHeight,
            rect.MidX + halfWidth,
            rect.MidY + halfHeight);
    }
}
