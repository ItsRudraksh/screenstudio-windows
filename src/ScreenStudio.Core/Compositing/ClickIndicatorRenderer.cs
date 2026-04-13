using SkiaSharp;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Compositing;

/// <summary>
/// Draws expanding ring animations at click positions.
/// </summary>
public sealed class ClickIndicatorRenderer
{
    private readonly SKPaint _ringPaint;
    private readonly SKPaint _fillPaint;

    public ClickIndicatorRenderer()
    {
        _ringPaint = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
        };

        _fillPaint = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Fill,
        };
    }

    /// <summary>
    /// Draws a click indicator ring at the given position.
    /// Progress: 0.0 = just clicked (small, opaque), 1.0 = fully expanded and transparent.
    /// </summary>
    public void Draw(
        SKCanvas canvas,
        float x,
        float y,
        float progress,
        ClickIndicatorStyle style,
        uint color,
        float maxRadius)
    {
        float clampedProgress = Math.Clamp(progress, 0f, 1f);
        if (maxRadius <= 0.1f)
            return;

        var baseColor = CreateAnimatedColor(color, 1f - clampedProgress);
        switch (style)
        {
            case ClickIndicatorStyle.Ripple:
                DrawRipple(canvas, x, y, clampedProgress, baseColor, maxRadius);
                break;
            case ClickIndicatorStyle.Spotlight:
                DrawSpotlight(canvas, x, y, clampedProgress, baseColor, maxRadius);
                break;
            default:
                DrawRing(canvas, x, y, clampedProgress, baseColor, maxRadius);
                break;
        }
    }

    private void DrawRing(SKCanvas canvas, float x, float y, float progress, SKColor color, float maxRadius)
    {
        float radius = maxRadius * progress;
        float strokeWidth = 3f * (1f - progress);

        if (radius < 0.5f || strokeWidth < 0.1f || color.Alpha == 0)
            return;

        _ringPaint.Color = color;
        _ringPaint.StrokeWidth = strokeWidth;
        canvas.DrawCircle(x, y, radius, _ringPaint);
    }

    private void DrawRipple(SKCanvas canvas, float x, float y, float progress, SKColor color, float maxRadius)
    {
        DrawRing(canvas, x, y, progress, color, maxRadius);

        float echoProgress = Math.Clamp((progress - 0.2f) / 0.8f, 0f, 1f);
        float echoOpacity = 0.65f * (1f - echoProgress);
        if (echoOpacity <= 0.01f)
            return;

        float radius = maxRadius * (0.2f + (0.8f * echoProgress));
        float strokeWidth = 2.2f * (1f - echoProgress);
        if (radius < 0.5f || strokeWidth < 0.1f)
            return;

        _ringPaint.Color = color.WithAlpha((byte)Math.Clamp((int)MathF.Round(color.Alpha * echoOpacity), 0, 255));
        _ringPaint.StrokeWidth = strokeWidth;
        canvas.DrawCircle(x, y, radius, _ringPaint);
    }

    private void DrawSpotlight(SKCanvas canvas, float x, float y, float progress, SKColor color, float maxRadius)
    {
        float fillOpacity = 0.28f * (1f - progress);
        if (fillOpacity > 0.01f)
        {
            float fillRadius = maxRadius * (0.18f + (0.2f * (1f - progress)));
            _fillPaint.Color = color.WithAlpha((byte)Math.Clamp((int)MathF.Round(color.Alpha * fillOpacity), 0, 255));
            canvas.DrawCircle(x, y, fillRadius, _fillPaint);
        }

        float ringProgress = Math.Clamp(0.25f + (progress * 0.75f), 0f, 1f);
        var ringColor = color.WithAlpha((byte)Math.Clamp((int)MathF.Round(color.Alpha * 0.9f), 0, 255));
        DrawRing(canvas, x, y, ringProgress, ringColor, maxRadius);
    }

    private static SKColor CreateAnimatedColor(uint color, float opacity)
    {
        byte r = (byte)((color >> 16) & 0xFF);
        byte g = (byte)((color >> 8) & 0xFF);
        byte b = (byte)(color & 0xFF);
        byte alpha = (byte)Math.Clamp((int)MathF.Round(255f * Math.Clamp(opacity, 0f, 1f)), 0, 255);
        return new SKColor(r, g, b, alpha);
    }

    public void Dispose()
    {
        _ringPaint.Dispose();
        _fillPaint.Dispose();
    }
}
