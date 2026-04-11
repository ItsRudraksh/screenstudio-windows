using SkiaSharp;

namespace ScreenStudio.Core.Compositing;

/// <summary>
/// Draws expanding ring animations at click positions.
/// </summary>
public sealed class ClickIndicatorRenderer
{
    private readonly SKPaint _ringPaint;

    public ClickIndicatorRenderer()
    {
        _ringPaint = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
        };
    }

    /// <summary>
    /// Draws a click indicator ring at the given position.
    /// Progress: 0.0 = just clicked (small, opaque), 1.0 = fully expanded and transparent.
    /// </summary>
    public void Draw(
        SKCanvas canvas, float x, float y, float progress,
        uint color, float maxRadius)
    {
        float clampedProgress = Math.Clamp(progress, 0f, 1f);

        float radius = maxRadius * clampedProgress;
        float strokeWidth = 3f * (1f - clampedProgress);
        byte alpha = (byte)(255 * (1f - clampedProgress));

        if (radius < 0.5f || strokeWidth < 0.1f || alpha == 0) return;

        // Decompose the ARGB color, override alpha with animation alpha
        byte r = (byte)((color >> 16) & 0xFF);
        byte g = (byte)((color >> 8) & 0xFF);
        byte b = (byte)(color & 0xFF);

        _ringPaint.Color = new SKColor(r, g, b, alpha);
        _ringPaint.StrokeWidth = strokeWidth;

        canvas.DrawCircle(x, y, radius, _ringPaint);
    }

    public void Dispose()
    {
        _ringPaint.Dispose();
    }
}
