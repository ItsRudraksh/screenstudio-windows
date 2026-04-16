using SkiaSharp;
using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Compositing;

/// <summary>
/// Renders a circular or rounded-rect Picture-in-Picture webcam overlay onto the canvas.
/// All SKPaint and SKBitmap objects are pre-allocated and reused every frame.
/// </summary>
public sealed class WebcamRenderer : IDisposable
{
    internal const int LayoutMargin = 16;

    private readonly ExportSettings _settings;
    private readonly SKBitmap _webcamBitmap;
    private readonly SKPaint _borderPaint;
    private readonly SKPaint _drawPaint;
    private readonly SKPath _clipPath;

    public WebcamRenderer(int webcamWidth, int webcamHeight, ExportSettings settings)
    {
        _settings = settings;
        _webcamBitmap = new SKBitmap(webcamWidth, webcamHeight, SKColorType.Bgra8888, SKAlphaType.Premul);

        uint borderColor = settings.WebcamBorderColor;
        _borderPaint = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = settings.WebcamBorderWidth,
            Color = new SKColor(
                (byte)((borderColor >> 16) & 0xFF),
                (byte)((borderColor >> 8) & 0xFF),
                (byte)(borderColor & 0xFF),
                (byte)((borderColor >> 24) & 0xFF)),
        };

        _drawPaint = new SKPaint
        {
            IsAntialias = true,
            FilterQuality = SKFilterQuality.High,
        };

        _clipPath = new SKPath();
    }

    public SKRect GetBaseDestinationRect(OutputRectF safeRect)
    {
        int pipDiameter = (int)(_settings.WebcamSizePercent * safeRect.Width);
        pipDiameter = Math.Max(64, pipDiameter);
        int pipX;
        int pipY;

        switch (_settings.WebcamPosition)
        {
            case WebcamPosition.BottomLeft:
                pipX = (int)(safeRect.Left + LayoutMargin);
                pipY = (int)(safeRect.Bottom - pipDiameter - LayoutMargin);
                break;
            case WebcamPosition.BottomRight:
                pipX = (int)(safeRect.Right - pipDiameter - LayoutMargin);
                pipY = (int)(safeRect.Bottom - pipDiameter - LayoutMargin);
                break;
            case WebcamPosition.TopLeft:
                pipX = (int)(safeRect.Left + LayoutMargin);
                pipY = (int)(safeRect.Top + LayoutMargin);
                break;
            case WebcamPosition.TopRight:
            default:
                pipX = (int)(safeRect.Right - pipDiameter - LayoutMargin);
                pipY = (int)(safeRect.Top + LayoutMargin);
                break;
        }

        return new SKRect(pipX, pipY, pipX + pipDiameter, pipY + pipDiameter);
    }

    public void Render(SKCanvas canvas, ReadOnlySpan<byte> webcamPixels, WebcamReactiveLayoutState layout)
    {
        CopyPixels(webcamPixels);

        var pipRect = layout.DestinationRect;
        float pipSize = MathF.Min(pipRect.Width, pipRect.Height);

        canvas.Save();
        if (_settings.WebcamShape == WebcamShape.Circle)
        {
            _clipPath.Reset();
            _clipPath.AddCircle(pipRect.MidX, pipRect.MidY, pipSize / 2f);
            canvas.ClipPath(_clipPath, antialias: true);
        }
        else
        {
            float rr = pipSize * 0.12f;
            canvas.ClipRoundRect(new SKRoundRect(pipRect, rr, rr), antialias: true);
        }

        canvas.DrawBitmap(_webcamBitmap, GetSourceCropRect(pipRect), pipRect, _drawPaint);
        canvas.Restore();

        if (_settings.WebcamBorderWidth <= 0f)
            return;

        if (_settings.WebcamShape == WebcamShape.Circle)
        {
            canvas.DrawCircle(pipRect.MidX, pipRect.MidY, pipSize / 2f, _borderPaint);
        }
        else
        {
            float rr = pipSize * 0.12f;
            canvas.DrawRoundRect(new SKRoundRect(pipRect, rr, rr), _borderPaint);
        }
    }

    public void RenderFullScreen(SKCanvas canvas, ReadOnlySpan<byte> webcamPixels, SKRect destinationRect)
    {
        CopyPixels(webcamPixels);

        canvas.Save();
        canvas.ClipRoundRect(
            new SKRoundRect(destinationRect, _settings.CornerRadius, _settings.CornerRadius),
            antialias: true);
        canvas.DrawBitmap(
            _webcamBitmap,
            GetSourceCropRect(destinationRect),
            destinationRect,
            _drawPaint);
        canvas.Restore();
    }

    private void CopyPixels(ReadOnlySpan<byte> webcamPixels)
    {
        int byteCount = _webcamBitmap.Width * _webcamBitmap.Height * 4;
        unsafe
        {
            fixed (byte* ptr = webcamPixels)
            {
                Buffer.MemoryCopy(ptr, (void*)_webcamBitmap.GetPixels(), byteCount, byteCount);
            }
        }
    }

    internal SKRect GetSourceCropRect(SKRect destinationRect)
    {
        float sourceAspect = _webcamBitmap.Width / (float)_webcamBitmap.Height;
        float destinationAspect = destinationRect.Width / destinationRect.Height;
        SKRect aspectFillRect;

        if (destinationAspect >= sourceAspect)
        {
            float requiredSourceHeight = _webcamBitmap.Width / destinationAspect;
            float top = (_webcamBitmap.Height - requiredSourceHeight) * 0.5f;
            aspectFillRect = new SKRect(0, top, _webcamBitmap.Width, top + requiredSourceHeight);
        }
        else
        {
            float requiredSourceWidth = _webcamBitmap.Height * destinationAspect;
            float left = (_webcamBitmap.Width - requiredSourceWidth) * 0.5f;
            aspectFillRect = new SKRect(left, 0, left + requiredSourceWidth, _webcamBitmap.Height);
        }

        float zoom = Math.Clamp(_settings.WebcamCropZoom, 1.0f, 1.35f);
        if (zoom <= 1.0001f)
            return aspectFillRect;

        float zoomedWidth = Math.Max(1f, aspectFillRect.Width / zoom);
        float zoomedHeight = Math.Max(1f, aspectFillRect.Height / zoom);
        float halfWidth = zoomedWidth * 0.5f;
        float halfHeight = zoomedHeight * 0.5f;
        return new SKRect(
            aspectFillRect.MidX - halfWidth,
            aspectFillRect.MidY - halfHeight,
            aspectFillRect.MidX + halfWidth,
            aspectFillRect.MidY + halfHeight);
    }

    public void Dispose()
    {
        _webcamBitmap.Dispose();
        _borderPaint.Dispose();
        _drawPaint.Dispose();
        _clipPath.Dispose();
    }
}
