using SkiaSharp;

namespace ScreenStudio.Core.Compositing;

public sealed class FocusRegionRenderer : IDisposable
{
    private readonly SKPaint _dimPaint = new() { IsAntialias = true };

    public void Draw(SKCanvas canvas, SKRect screenRect, SKRect focusRect, float outsideDimOpacity)
    {
        ArgumentNullException.ThrowIfNull(canvas);

        if (outsideDimOpacity <= 0.001f)
            return;

        var boundedFocus = new SKRect(
            MathF.Max(screenRect.Left, focusRect.Left),
            MathF.Max(screenRect.Top, focusRect.Top),
            MathF.Min(screenRect.Right, focusRect.Right),
            MathF.Min(screenRect.Bottom, focusRect.Bottom));

        _dimPaint.Color = new SKColor(0, 0, 0, (byte)Math.Clamp(outsideDimOpacity * 255f, 0f, 255f));

        if (boundedFocus.Left >= boundedFocus.Right || boundedFocus.Top >= boundedFocus.Bottom)
        {
            canvas.DrawRect(screenRect, _dimPaint);
            return;
        }

        if (boundedFocus.Top > screenRect.Top)
            canvas.DrawRect(screenRect.Left, screenRect.Top, screenRect.Width, boundedFocus.Top - screenRect.Top, _dimPaint);

        if (boundedFocus.Bottom < screenRect.Bottom)
            canvas.DrawRect(screenRect.Left, boundedFocus.Bottom, screenRect.Width, screenRect.Bottom - boundedFocus.Bottom, _dimPaint);

        if (boundedFocus.Left > screenRect.Left)
            canvas.DrawRect(screenRect.Left, boundedFocus.Top, boundedFocus.Left - screenRect.Left, boundedFocus.Height, _dimPaint);

        if (boundedFocus.Right < screenRect.Right)
            canvas.DrawRect(boundedFocus.Right, boundedFocus.Top, screenRect.Right - boundedFocus.Right, boundedFocus.Height, _dimPaint);
    }

    public void Dispose() => _dimPaint.Dispose();
}
