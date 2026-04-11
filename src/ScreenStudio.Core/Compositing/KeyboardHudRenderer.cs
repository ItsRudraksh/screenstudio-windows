using SkiaSharp;
using ScreenStudio.Core.Export;

namespace ScreenStudio.Core.Compositing;

/// <summary>
/// Renders a keyboard shortcut HUD pill at the bottom-center of the canvas.
/// Stateless per-frame — receives the display string and draws it.
/// </summary>
public sealed class KeyboardHudRenderer : IDisposable
{
    private readonly SKPaint _bgPaint;
    private readonly SKPaint _textPaint;
    private readonly SKFont _font;

    public KeyboardHudRenderer(uint backgroundColor, uint textColor, float fontSize)
    {
        var typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold)
                       ?? SKTypeface.Default;

        _font = new SKFont(typeface, fontSize);

        _bgPaint = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(
                (byte)((backgroundColor >> 16) & 0xFF),
                (byte)((backgroundColor >> 8)  & 0xFF),
                (byte)(backgroundColor & 0xFF),
                (byte)((backgroundColor >> 24) & 0xFF)),
            Style = SKPaintStyle.Fill,
        };

        _textPaint = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(
                (byte)((textColor >> 16) & 0xFF),
                (byte)((textColor >> 8)  & 0xFF),
                (byte)(textColor & 0xFF),
                (byte)((textColor >> 24) & 0xFF)),
        };
    }

    /// <summary>
    /// Draws the HUD pill at bottom-center of the canvas.
    /// </summary>
    /// <param name="canvas">The SkiaSharp canvas to draw on.</param>
    /// <param name="displayText">Formatted shortcut string, e.g. "Ctrl + S".</param>
    /// <param name="canvasWidth">Total canvas width in pixels.</param>
    /// <param name="canvasHeight">Total canvas height in pixels.</param>
    /// <param name="bottomMargin">Distance from canvas bottom edge to pill bottom.</param>
    public void Draw(SKCanvas canvas, string displayText, OutputRectF safeRect, float bottomMargin)
    {
        // Measure text bounds
        var textBounds = new SKRect();
        float textWidth = _font.MeasureText(displayText, out textBounds, _textPaint);

        float hPadding = 20f;   // horizontal padding inside pill
        float vPadding = 10f;   // vertical padding inside pill

        float pillWidth  = textWidth + 2 * hPadding;
        float pillHeight = textBounds.Height + 2 * vPadding;
        float cornerRadius = pillHeight / 2f;  // fully rounded ends

        float pillX = safeRect.Left + ((safeRect.Width - pillWidth) * 0.5f);
        float pillY = safeRect.Bottom - bottomMargin - pillHeight;

        var pillRect = new SKRoundRect(
            new SKRect(pillX, pillY, pillX + pillWidth, pillY + pillHeight),
            cornerRadius, cornerRadius);

        // Draw pill background
        canvas.DrawRoundRect(pillRect, _bgPaint);

        // Draw text centered in pill
        float textX = pillX + hPadding;
        float textY = pillY + vPadding + (-textBounds.Top);  // baseline offset

        canvas.DrawText(displayText, textX, textY, _font, _textPaint);
    }

    public void Dispose()
    {
        _bgPaint.Dispose();
        _textPaint.Dispose();
        _font.Dispose();
    }
}
