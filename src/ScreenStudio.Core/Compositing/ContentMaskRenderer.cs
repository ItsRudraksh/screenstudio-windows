using SkiaSharp;

namespace ScreenStudio.Core.Compositing;

public sealed class ContentMaskRenderer : IDisposable
{
    private readonly SKPaint _maskPaint = new() { IsAntialias = true };

    public void Draw(SKCanvas canvas, SKRect maskRect, float opacity)
    {
        ArgumentNullException.ThrowIfNull(canvas);

        if (opacity <= 0.001f)
            return;

        if (maskRect.Left >= maskRect.Right || maskRect.Top >= maskRect.Bottom)
            return;

        _maskPaint.Color = new SKColor(0, 0, 0, (byte)Math.Clamp(opacity * 255f, 0f, 255f));
        canvas.DrawRect(maskRect, _maskPaint);
    }

    public void Dispose() => _maskPaint.Dispose();
}
