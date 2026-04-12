using System.Runtime.InteropServices;
using SkiaSharp;
using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.PostProcessing;

namespace ScreenStudio.Core.Compositing;

/// <summary>Snapshot of a click indicator's animation state for a single frame.</summary>
public readonly record struct ClickIndicatorState(
    float X, float Y, float Progress);  // Progress: 0.0 = just clicked, 1.0 = fully faded

/// <summary>
/// 5-layer SkiaSharp compositing renderer.
/// Reuses pre-allocated SKBitmap and SKCanvas every frame — zero per-frame allocations.
/// </summary>
public sealed class FrameCompositor : IDisposable
{
    private readonly ExportSettings _settings;
    private readonly int _sourceWidth;
    private readonly int _sourceHeight;
    private readonly int _canvasWidth;
    private readonly int _canvasHeight;
    private readonly OutputLayoutPlan _layoutPlan;
    private readonly SKRect _screenRect;
    private readonly SKRect _sourceViewportRect;
    private readonly FocusRegionResolvedRegion? _focusRegion;
    private readonly ContentMaskResolvedRegion? _contentMask;

    // Pre-allocated rendering resources
    private readonly SKBitmap _canvasBitmap;   // output canvas, reused every frame
    private readonly SKCanvas _canvas;          // wraps _canvasBitmap
    private readonly SKBitmap _sourceBitmap;   // source frame, pixels overwritten each frame

    private readonly CursorRenderer _cursorRenderer;
    private readonly ClickIndicatorRenderer _clickRenderer;
    private readonly ContentMaskRenderer? _contentMaskRenderer;
    private readonly FocusRegionRenderer? _focusRegionRenderer;
    private readonly KeyboardHudRenderer? _hudRenderer;
    private readonly WebcamReactiveLayoutResolver _webcamLayoutResolver;
    private WebcamRenderer? _webcamRenderer;

    // Pre-built paints (reused every frame — no per-frame allocations)
    private readonly SKPaint _shadowPaint;
    private readonly SKPaint _screenPaint;
    private SKShader? _backgroundShader;

    // Motion blur state
    private ZoomState _previousZoom;        // tracks last frame's zoom for delta computation
    private SKImageFilter? _blurFilter;     // cached blur filter, recreated only when sigma changes
    private float _lastBlurSigma;           // tracks current cached sigma to avoid re-allocation
    private readonly SKPaint _blurPaint;    // dedicated paint for blurred screen draw

    /// <summary>Width of the composited output canvas in pixels.</summary>
    public int CanvasWidth => _canvasWidth;

    /// <summary>Height of the composited output canvas in pixels.</summary>
    public int CanvasHeight => _canvasHeight;

    public FrameCompositor(
        int sourceWidth,
        int sourceHeight,
        ExportSettings settings,
        OutputLayoutPlan? layoutPlan = null)
    {
        _settings = settings;
        _sourceWidth = sourceWidth;
        _sourceHeight = sourceHeight;
        _layoutPlan = layoutPlan ?? OutputLayoutResolver.Resolve(sourceWidth, sourceHeight, settings);
        _canvasWidth = _layoutPlan.CanvasWidth;
        _canvasHeight = _layoutPlan.CanvasHeight;
        _screenRect = ToSkRect(_layoutPlan.ScreenRect);
        _sourceViewportRect = ToSkRect(_layoutPlan.SourceViewportRect);
        _contentMask = ContentMaskResolver.Resolve(sourceWidth, sourceHeight, _layoutPlan, settings.ContentMask);
        _focusRegion = FocusRegionResolver.Resolve(sourceWidth, sourceHeight, _layoutPlan, settings.FocusRegion);

        // Pre-allocate bitmaps
        _canvasBitmap = new SKBitmap(_canvasWidth, _canvasHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        _canvas = new SKCanvas(_canvasBitmap);
        _sourceBitmap = new SKBitmap(sourceWidth, sourceHeight, SKColorType.Bgra8888, SKAlphaType.Premul);

        _cursorRenderer = new CursorRenderer();
        _clickRenderer = new ClickIndicatorRenderer();
        _contentMaskRenderer = _contentMask is null ? null : new ContentMaskRenderer();
        _focusRegionRenderer = _focusRegion is null ? null : new FocusRegionRenderer();
        _webcamLayoutResolver = new WebcamReactiveLayoutResolver(settings);

        if (settings.KeyboardHudEnabled)
        {
            _hudRenderer = new KeyboardHudRenderer(
                settings.KeyboardHudBackgroundColor,
                settings.KeyboardHudTextColor,
                settings.KeyboardHudFontSize);
        }

        // Build shadow paint using drop shadow image filter
        _shadowPaint = new SKPaint
        {
            IsAntialias = true,
            ImageFilter = SKImageFilter.CreateDropShadow(
                dx: settings.ShadowOffsetX,
                dy: settings.ShadowOffsetY,
                sigmaX: settings.ShadowBlurRadius / 2f,
                sigmaY: settings.ShadowBlurRadius / 2f,
                color: new SKColor(0, 0, 0, (byte)(255 * settings.ShadowOpacity))),
        };

        _screenPaint = new SKPaint { IsAntialias = true };

        // Motion blur: frame-0-safe init (Scale=1.0 → deltaScale=0 on first call)
        _previousZoom = new ZoomState(sourceWidth / 2f, sourceHeight / 2f, 1.0f);
        _blurPaint = new SKPaint { IsAntialias = true };
        _lastBlurSigma = 0f;

        // Build background shader
        BuildBackgroundShader();
    }

    /// <summary>
    /// Initializes the WebcamRenderer with the webcam's native resolution.
    /// Call once from ExportPipeline before the frame loop, after loading SessionMetadata.
    /// Only has effect if settings.WebcamPipEnabled is true.
    /// </summary>
    public void SetupWebcamRenderer(int webcamWidth, int webcamHeight)
    {
        if (!_settings.WebcamPipEnabled) return;
        _webcamRenderer?.Dispose();
        _webcamRenderer = new WebcamRenderer(webcamWidth, webcamHeight, _settings);
    }

    private void BuildBackgroundShader()
    {
        _backgroundShader?.Dispose();

        if (_settings.UseGradientBackground)
        {
            uint c1 = _settings.BackgroundColor;
            uint c2 = _settings.BackgroundGradientEndColor;

            _backgroundShader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0),
                new SKPoint(_canvasWidth, _canvasHeight),
                new[]
                {
                    new SKColor((byte)(c1 >> 16), (byte)(c1 >> 8), (byte)c1, (byte)(c1 >> 24)),
                    new SKColor((byte)(c2 >> 16), (byte)(c2 >> 8), (byte)c2, (byte)(c2 >> 24)),
                },
                null,
                SKShaderTileMode.Clamp);
        }
        else
        {
            _backgroundShader = null;
        }
    }

    /// <summary>
    /// Composites a single frame. Writes the result into outputBuffer.
    /// </summary>
    /// <param name="sourcePixels">Raw BGRA pixels from decoded screen.mp4 frame.</param>
    /// <param name="zoom">Current zoom state.</param>
    /// <param name="activeClicks">Click indicators currently animating.</param>
    /// <param name="keyboardHud">Formatted shortcut string for HUD overlay, or null to skip.</param>
    /// <param name="outputBuffer">Pre-allocated BGRA buffer (canvasWidth × canvasHeight × 4 bytes).</param>
    public void ComposeFrame(
        ReadOnlySpan<byte> sourcePixels,
        CursorPresentationState cursor,
        ZoomState zoom,
        ReadOnlySpan<ClickIndicatorState> activeClicks,
        string? keyboardHud,
        ReadOnlySpan<byte> webcamPixels,
        byte[] outputBuffer)
    {
        // Copy source pixels into _sourceBitmap via Marshal.Copy (zero-allocation per frame)
        int frameSize = _sourceWidth * _sourceHeight * 4;
        unsafe
        {
            fixed (byte* ptr = sourcePixels)
            {
                Buffer.MemoryCopy(ptr, (void*)_sourceBitmap.GetPixels(), frameSize, frameSize);
            }
        }

        var roundRect = new SKRoundRect(_screenRect, _settings.CornerRadius, _settings.CornerRadius);

        // ──────────────────────────────────────────────────────
        // Layer 1: Clear canvas with background color or gradient
        // ──────────────────────────────────────────────────────
        _canvas.Clear();
        using (var bgPaint = new SKPaint())
        {
            if (_backgroundShader != null)
            {
                bgPaint.Shader = _backgroundShader;
            }
            else
            {
                uint c = _settings.BackgroundColor;
                bgPaint.Color = new SKColor(
                    (byte)(c >> 16), (byte)(c >> 8), (byte)c, (byte)(c >> 24));
            }
            _canvas.DrawRect(0, 0, _canvasWidth, _canvasHeight, bgPaint);
        }

        // ──────────────────────────────────────────────────────
        // Layer 2 + transform: Apply zoom matrix then draw content
        // Zoom guard: only apply when scale > 1.001f to avoid sub-pixel jitter
        // ──────────────────────────────────────────────────────
        bool hasZoom = zoom.Scale > 1.001f;
        if (hasZoom)
        {
            var clampedFocus = SourceViewportMapper.ClampSourcePointToViewport(zoom.FocusX, zoom.FocusY, _layoutPlan);
            float canvasFocusX = MapSourceToCanvasX(clampedFocus.X);
            float canvasFocusY = MapSourceToCanvasY(clampedFocus.Y);

            var zoomMatrix = SKMatrix.Identity;
            zoomMatrix = zoomMatrix.PostConcat(
                SKMatrix.CreateTranslation(-canvasFocusX, -canvasFocusY));
            zoomMatrix = zoomMatrix.PostConcat(
                SKMatrix.CreateScale(zoom.Scale, zoom.Scale));
            zoomMatrix = zoomMatrix.PostConcat(
                SKMatrix.CreateTranslation(_canvasWidth / 2f, _canvasHeight / 2f));

            _canvas.Save();
            _canvas.SetMatrix(zoomMatrix);
        }

        // Layer 3: Drop shadow behind screen frame
        _canvas.DrawRoundRect(roundRect, _shadowPaint);

        // Layer 4: Screen content with rounded corners + optional motion blur
        float deltaScale = zoom.Scale - _previousZoom.Scale;
        float absDelta = MathF.Abs(deltaScale);
        bool applyBlur = _settings.MotionBlurEnabled && absDelta > _settings.MotionBlurThreshold;

        SKPaint drawPaint;
        if (applyBlur)
        {
            // Sigma scales linearly with |deltaScale| × intensity × scale factor
            // scaleFactor of 80 maps typical deltaScale range (0.003–0.03) to sigma range (0.1–2.4) at intensity=1.0
            float sigma = absDelta * _settings.MotionBlurIntensity * 80f;
            sigma = MathF.Min(sigma, _settings.MotionBlurMaxSigma);

            // Only rebuild the filter if sigma actually changed (avoid per-frame allocation)
            if (MathF.Abs(sigma - _lastBlurSigma) > 0.01f)
            {
                _blurFilter?.Dispose();
                _blurFilter = SKImageFilter.CreateBlur(sigma, sigma);
                _blurPaint.ImageFilter = _blurFilter;
                _lastBlurSigma = sigma;
            }
            drawPaint = _blurPaint;
        }
        else
        {
            drawPaint = _screenPaint;
        }

        _canvas.Save();
        _canvas.ClipRoundRect(roundRect, antialias: true);
        _canvas.DrawBitmap(_sourceBitmap, _sourceViewportRect, _screenRect, drawPaint);
        if (_contentMaskRenderer is not null && _contentMask is not null)
            _contentMaskRenderer.Draw(_canvas, ToSkRect(_contentMask.CanvasRect), _contentMask.Opacity);
        if (_focusRegionRenderer is not null && _focusRegion is not null)
            _focusRegionRenderer.Draw(_canvas, _screenRect, ToSkRect(_focusRegion.CanvasRect), _focusRegion.OutsideDimOpacity);
        _canvas.Restore();

        // Layer 5: Cursor overlay at smoothed position (in source coords → offset by padding)
        if (TryMapSourceToCanvas(cursor.SourceX, cursor.SourceY, out float sourceCursorCanvasX, out float sourceCursorCanvasY))
        {
            _cursorRenderer.Draw(
                _canvas,
                sourceCursorCanvasX,
                sourceCursorCanvasY,
                cursor.CursorType,
                _settings.CursorScale * _layoutPlan.ScreenScale,
                cursor.Opacity);
        }

        SKPoint? visibleCursorPoint = cursor.IsVisible && TryMapSourceToCanvas(cursor.SourceX, cursor.SourceY, out _, out _)
            ? GetVisibleCursorCanvasPoint(cursor.SourceX, cursor.SourceY, zoom)
            : null;

        // Layer 6: Click indicator rings
        if (_settings.ClickIndicatorEnabled)
        {
            for (int i = 0; i < activeClicks.Length; i++)
            {
                var click = activeClicks[i];
                if (!TryMapSourceToCanvas(click.X, click.Y, out float cX, out float cY))
                    continue;

                _clickRenderer.Draw(_canvas, cX, cY, click.Progress,
                    _settings.ClickIndicatorColor, _settings.ClickIndicatorMaxRadius * _layoutPlan.ScreenScale);
            }
        }

        if (hasZoom)
            _canvas.Restore();

        // Layer 5.5: Webcam PiP (in canvas-space, not affected by zoom)
        if (_webcamRenderer != null && !webcamPixels.IsEmpty)
        {
            var baseWebcamRect = _webcamRenderer.GetBaseDestinationRect(_layoutPlan.WebcamSafeRect);
            var webcamLayout = _webcamLayoutResolver.Resolve(baseWebcamRect, visibleCursorPoint, cursor.Opacity);
            _webcamRenderer.Render(_canvas, webcamPixels, webcamLayout);
        }

        // Layer 7: Keyboard shortcut HUD (topmost, outside zoom transform)
        if (_hudRenderer != null && keyboardHud != null)
        {
            float bottomMargin = Math.Max(12f, _settings.Padding * 0.5f);
            _hudRenderer.Draw(_canvas, keyboardHud, _layoutPlan.KeyboardHudSafeRect, bottomMargin);
        }

        // Update previous zoom for next frame's delta computation
        _previousZoom = zoom;

        // Flush canvas and copy pixels to output buffer
        _canvas.Flush();
        int outputSize = _canvasWidth * _canvasHeight * 4;
        Marshal.Copy(_canvasBitmap.GetPixels(), outputBuffer, 0, outputSize);
    }

    private SKPoint GetVisibleCursorCanvasPoint(
        float sourceX,
        float sourceY,
        ZoomState zoom)
    {
        if (!TryMapSourceToCanvas(sourceX, sourceY, out float mappedSourceX, out float mappedSourceY))
            return default;

        if (zoom.Scale <= 1.001f)
            return new SKPoint(mappedSourceX, mappedSourceY);

        var clampedFocus = SourceViewportMapper.ClampSourcePointToViewport(zoom.FocusX, zoom.FocusY, _layoutPlan);
        float canvasFocusX = MapSourceToCanvasX(clampedFocus.X);
        float canvasFocusY = MapSourceToCanvasY(clampedFocus.Y);
        float finalX = ((mappedSourceX - canvasFocusX) * zoom.Scale) + (_canvasWidth / 2f);
        float finalY = ((mappedSourceY - canvasFocusY) * zoom.Scale) + (_canvasHeight / 2f);
        return new SKPoint(finalX, finalY);
    }

    private bool TryMapSourceToCanvas(float sourceX, float sourceY, out float canvasX, out float canvasY)
        => SourceViewportMapper.TryMapSourcePointToCanvas(sourceX, sourceY, _layoutPlan, out canvasX, out canvasY);

    private float MapSourceToCanvasX(float sourceX)
        => SourceViewportMapper.TryMapSourcePointToCanvas(sourceX, _layoutPlan.SourceViewportRect.Top, _layoutPlan, out float canvasX, out _)
            ? canvasX
            : _screenRect.Left;

    private float MapSourceToCanvasY(float sourceY)
        => SourceViewportMapper.TryMapSourcePointToCanvas(_layoutPlan.SourceViewportRect.Left, sourceY, _layoutPlan, out _, out float canvasY)
            ? canvasY
            : _screenRect.Top;

    private static SKRect ToSkRect(OutputRectF rect) =>
        new(rect.Left, rect.Top, rect.Right, rect.Bottom);

    public void Dispose()
    {
        _canvas.Dispose();
        _canvasBitmap.Dispose();
        _sourceBitmap.Dispose();
        _shadowPaint.Dispose();
        _screenPaint.Dispose();
        _blurPaint.Dispose();
        _blurFilter?.Dispose();
        _backgroundShader?.Dispose();
        _cursorRenderer.Dispose();
        _clickRenderer.Dispose();
        _contentMaskRenderer?.Dispose();
        _focusRegionRenderer?.Dispose();
        _hudRenderer?.Dispose();
        _webcamRenderer?.Dispose();
    }
}
