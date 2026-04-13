using SkiaSharp;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Compositing;

/// <summary>
/// Renders cursor shapes as vector geometry with hotspot-aware definitions.
/// </summary>
public sealed class CursorRenderer
{
    private const float CustomCursorBaseSizePx = 28f;

    private readonly SKPaint _shadowPaint;
    private readonly SKPaint _fillPaint;
    private readonly SKPaint _strokePaint;
    private readonly SKPaint _accentPaint;
    private readonly SKPaint _imagePaint;

    public CursorRenderer()
    {
        _shadowPaint = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(0, 0, 0, 72),
            Style = SKPaintStyle.Fill,
        };

        _fillPaint = new SKPaint
        {
            IsAntialias = true,
            Color = SKColors.White,
            Style = SKPaintStyle.Fill,
        };

        _strokePaint = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(20, 20, 20, 215),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.25f,
            StrokeJoin = SKStrokeJoin.Round,
            StrokeCap = SKStrokeCap.Round,
        };

        _accentPaint = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(255, 255, 255, 180),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1f,
            StrokeCap = SKStrokeCap.Round,
        };

        _imagePaint = new SKPaint
        {
            IsAntialias = true,
        };
    }

    public void Draw(
        SKCanvas canvas,
        float x,
        float y,
        string cursorType,
        float scale,
        float opacity = 1f,
        SKImage? customCursorImage = null,
        CustomCursorHotspotMode customCursorHotspot = CustomCursorHotspotMode.TopLeft)
    {
        opacity = Math.Clamp(opacity, 0f, 1f);
        if (opacity <= 0.001f)
            return;

        if (customCursorImage is not null)
        {
            DrawCustomCursor(canvas, x, y, scale, opacity, customCursorImage, customCursorHotspot);
            return;
        }

        var definition = GetDefinition(cursorType);
        byte opacityAlpha = (byte)Math.Clamp((int)MathF.Round(opacity * 255f), 0, 255);
        ApplyAlpha(_shadowPaint, 72, opacityAlpha);
        ApplyAlpha(_fillPaint, 255, opacityAlpha);
        ApplyAlpha(_strokePaint, 215, opacityAlpha);
        ApplyAlpha(_accentPaint, 180, opacityAlpha);

        canvas.Save();
        canvas.Translate(x, y);
        canvas.Scale(scale, scale);

        if (definition.ShadowOffsetX != 0f || definition.ShadowOffsetY != 0f)
        {
            canvas.Save();
            canvas.Translate(definition.ShadowOffsetX, definition.ShadowOffsetY);
            using var shadowPath = definition.CreatePath();
            canvas.DrawPath(shadowPath, _shadowPaint);
            canvas.Restore();
        }

        using var path = definition.CreatePath();
        canvas.DrawPath(path, _fillPaint);
        canvas.DrawPath(path, _strokePaint);

        if (definition.AccentStroke is not null)
        {
            using var accent = definition.AccentStroke();
            canvas.DrawPath(accent, _accentPaint);
        }

        canvas.Restore();
    }

    private void DrawCustomCursor(
        SKCanvas canvas,
        float x,
        float y,
        float scale,
        float opacity,
        SKImage customCursorImage,
        CustomCursorHotspotMode hotspot)
    {
        float longestSide = Math.Max(customCursorImage.Width, customCursorImage.Height);
        if (longestSide <= 0f)
            return;

        float targetLongestSide = CustomCursorBaseSizePx * Math.Max(0.1f, scale);
        float imageScale = targetLongestSide / longestSide;
        float drawWidth = customCursorImage.Width * imageScale;
        float drawHeight = customCursorImage.Height * imageScale;

        float offsetX = hotspot == CustomCursorHotspotMode.Center ? drawWidth * 0.5f : 0f;
        float offsetY = hotspot == CustomCursorHotspotMode.Center ? drawHeight * 0.5f : 0f;
        var destination = new SKRect(x - offsetX, y - offsetY, x - offsetX + drawWidth, y - offsetY + drawHeight);

        _imagePaint.Color = SKColors.White.WithAlpha((byte)Math.Clamp((int)MathF.Round(opacity * 255f), 0, 255));
        canvas.DrawImage(customCursorImage, destination, _imagePaint);
    }

    private static void ApplyAlpha(SKPaint paint, byte baseAlpha, byte opacityAlpha)
    {
        byte combined = (byte)((baseAlpha * opacityAlpha) / 255);
        paint.Color = paint.Color.WithAlpha(combined);
    }

    private static CursorDefinition GetDefinition(string? cursorType) =>
        NormalizeCursorType(cursorType) switch
        {
            "ibeam" => new CursorDefinition(BuildIBeamPath, BuildIBeamAccent),
            "hand" => new CursorDefinition(BuildHandPath, BuildHandAccent),
            "wait" => new CursorDefinition(BuildWaitPath, BuildWaitAccent, 0.85f, 1.15f),
            _ => new CursorDefinition(BuildArrowPath, BuildArrowAccent),
        };

    private static string NormalizeCursorType(string? cursorType) =>
        (cursorType ?? "arrow").Trim().ToLowerInvariant() switch
        {
            "text" => "ibeam",
            "pointer" => "hand",
            "appstarting" => "wait",
            "cross" or "size-ns" or "size-we" or "unknown" => "arrow",
            var normalized => normalized,
        };

    private static SKPath BuildArrowPath()
    {
        var path = new SKPath();
        path.MoveTo(0f, 0f);
        path.LineTo(0.35f, 21.2f);
        path.LineTo(4.3f, 17.4f);
        path.LineTo(8.1f, 26.6f);
        path.LineTo(11.2f, 25.2f);
        path.LineTo(7.8f, 16.6f);
        path.LineTo(13.9f, 16.1f);
        path.LineTo(0f, 0f);
        path.Close();
        return path;
    }

    private static SKPath BuildArrowAccent()
    {
        var accent = new SKPath();
        accent.MoveTo(1.5f, 4f);
        accent.LineTo(2.2f, 15f);
        return accent;
    }

    private static SKPath BuildIBeamPath()
    {
        var path = new SKPath();
        path.AddRoundRect(new SKRoundRect(new SKRect(-1.35f, -12.5f, 1.35f, 12.5f), 0.9f, 0.9f));
        path.AddRoundRect(new SKRoundRect(new SKRect(-5.7f, -13.7f, 5.7f, -10.7f), 1.2f, 1.2f));
        path.AddRoundRect(new SKRoundRect(new SKRect(-5.7f, 10.7f, 5.7f, 13.7f), 1.2f, 1.2f));
        return path;
    }

    private static SKPath BuildIBeamAccent()
    {
        var accent = new SKPath();
        accent.MoveTo(0f, -10.2f);
        accent.LineTo(0f, 10.2f);
        return accent;
    }

    private static SKPath BuildHandPath()
    {
        var path = new SKPath();
        path.MoveTo(1.8f, -13.2f);
        path.CubicTo(0.2f, -13.2f, -0.9f, -12f, -0.9f, -10.2f);
        path.LineTo(-0.9f, -1.9f);
        path.LineTo(-2.6f, -4.8f);
        path.CubicTo(-3.5f, -6.2f, -5.2f, -6.7f, -6.6f, -5.8f);
        path.CubicTo(-8.0f, -4.9f, -8.4f, -3.2f, -7.5f, -1.8f);
        path.LineTo(-3.1f, 5.4f);
        path.LineTo(-3.1f, 12.4f);
        path.LineTo(8.9f, 12.4f);
        path.LineTo(8.9f, 2.1f);
        path.CubicTo(8.9f, 0.8f, 8.0f, -0.2f, 6.8f, -0.4f);
        path.LineTo(6.8f, -8.4f);
        path.CubicTo(6.8f, -10.2f, 5.7f, -11.4f, 4.0f, -11.4f);
        path.CubicTo(3.5f, -11.4f, 3.0f, -11.2f, 2.6f, -10.9f);
        path.LineTo(2.6f, -10.2f);
        path.CubicTo(2.6f, -12f, 2.4f, -13.2f, 1.8f, -13.2f);
        path.Close();
        return path;
    }

    private static SKPath BuildHandAccent()
    {
        var accent = new SKPath();
        accent.MoveTo(4.8f, -8.4f);
        accent.LineTo(4.8f, 7.8f);
        return accent;
    }

    private static SKPath BuildWaitPath()
    {
        var path = new SKPath
        {
            FillType = SKPathFillType.EvenOdd,
        };
        path.AddCircle(0f, 0f, 9.5f);
        path.AddCircle(0f, 0f, 5.2f);
        return path;
    }

    private static SKPath BuildWaitAccent()
    {
        var accent = new SKPath();
        accent.MoveTo(0f, -6.2f);
        accent.LineTo(0f, 0f);
        accent.LineTo(4.1f, 2.7f);
        return accent;
    }

    public void Dispose()
    {
        _shadowPaint.Dispose();
        _fillPaint.Dispose();
        _strokePaint.Dispose();
        _accentPaint.Dispose();
        _imagePaint.Dispose();
    }

    private readonly record struct CursorDefinition(
        Func<SKPath> CreatePath,
        Func<SKPath>? AccentStroke = null,
        float ShadowOffsetX = 1.25f,
        float ShadowOffsetY = 1.4f);
}
