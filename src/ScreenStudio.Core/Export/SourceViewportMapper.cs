using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Export;

public static class SourceViewportMapper
{
    private const float MinimumNormalizedSize = 0.05f;

    public static OutputRectF ResolveNormalizedViewport(CropRegionSettings? settings)
    {
        if (settings is null || !settings.Enabled || settings.IsFullFrame())
            return new OutputRectF(0f, 0f, 1f, 1f);

        float left = Math.Clamp(settings.Left, 0f, 1f - MinimumNormalizedSize);
        float top = Math.Clamp(settings.Top, 0f, 1f - MinimumNormalizedSize);
        float width = Math.Clamp(settings.Width, MinimumNormalizedSize, 1f);
        float height = Math.Clamp(settings.Height, MinimumNormalizedSize, 1f);
        float right = Math.Clamp(left + width, left + MinimumNormalizedSize, 1f);
        float bottom = Math.Clamp(top + height, top + MinimumNormalizedSize, 1f);
        return new OutputRectF(left, top, right, bottom);
    }

    public static OutputRectF ResolvePixelViewport(int sourceWidth, int sourceHeight, CropRegionSettings? settings)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceHeight);

        OutputRectF normalized = ResolveNormalizedViewport(settings);
        return new OutputRectF(
            normalized.Left * sourceWidth,
            normalized.Top * sourceHeight,
            normalized.Right * sourceWidth,
            normalized.Bottom * sourceHeight);
    }

    public static OutputRectF ClampRectToViewport(OutputRectF sourceRect, OutputRectF viewport)
    {
        float left = Math.Max(sourceRect.Left, viewport.Left);
        float top = Math.Max(sourceRect.Top, viewport.Top);
        float right = Math.Min(sourceRect.Right, viewport.Right);
        float bottom = Math.Min(sourceRect.Bottom, viewport.Bottom);
        return new OutputRectF(left, top, Math.Max(left, right), Math.Max(top, bottom));
    }

    public static bool TryProjectSourceRectToCanvas(OutputRectF sourceRect, OutputLayoutPlan layoutPlan, out OutputRectF canvasRect)
    {
        ArgumentNullException.ThrowIfNull(layoutPlan);

        OutputRectF clipped = ClampRectToViewport(sourceRect, layoutPlan.SourceViewportRect);
        if (clipped.Width <= 0f || clipped.Height <= 0f)
        {
            canvasRect = default;
            return false;
        }

        if (!TryMapSourcePointToCanvas(clipped.Left, clipped.Top, layoutPlan, out float left, out float top)
            || !TryMapSourcePointToCanvas(clipped.Right, clipped.Bottom, layoutPlan, out float right, out float bottom))
        {
            canvasRect = default;
            return false;
        }

        canvasRect = new OutputRectF(left, top, right, bottom);
        return true;
    }

    public static bool TryMapSourcePointToCanvas(float sourceX, float sourceY, OutputLayoutPlan layoutPlan, out float canvasX, out float canvasY)
    {
        ArgumentNullException.ThrowIfNull(layoutPlan);

        OutputRectF viewport = layoutPlan.SourceViewportRect;
        if (sourceX < viewport.Left || sourceX > viewport.Right || sourceY < viewport.Top || sourceY > viewport.Bottom)
        {
            canvasX = 0f;
            canvasY = 0f;
            return false;
        }

        float x = viewport.Width <= 0f ? 0f : (sourceX - viewport.Left) / viewport.Width;
        float y = viewport.Height <= 0f ? 0f : (sourceY - viewport.Top) / viewport.Height;
        canvasX = layoutPlan.ScreenRect.Left + (x * layoutPlan.ScreenRect.Width);
        canvasY = layoutPlan.ScreenRect.Top + (y * layoutPlan.ScreenRect.Height);
        return true;
    }

    public static (float X, float Y) ClampSourcePointToViewport(float sourceX, float sourceY, OutputLayoutPlan layoutPlan)
    {
        ArgumentNullException.ThrowIfNull(layoutPlan);

        OutputRectF viewport = layoutPlan.SourceViewportRect;
        return (
            Math.Clamp(sourceX, viewport.Left, viewport.Right),
            Math.Clamp(sourceY, viewport.Top, viewport.Bottom));
    }
}
