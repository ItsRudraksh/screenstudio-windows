using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Export;

public sealed record FocusRegionResolvedRegion(
    OutputRectF SourceRect,
    OutputRectF CanvasRect,
    float OutsideDimOpacity);

public static class FocusRegionResolver
{
    private const float MinimumNormalizedSize = 0.05f;

    public static FocusRegionResolvedRegion? Resolve(
        int sourceWidth,
        int sourceHeight,
        OutputLayoutPlan layoutPlan,
        FocusRegionSettings? settings)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceHeight);
        ArgumentNullException.ThrowIfNull(layoutPlan);

        if (settings is null || !settings.Enabled)
            return null;

        float left = Math.Clamp(settings.Left, 0f, 1f - MinimumNormalizedSize);
        float top = Math.Clamp(settings.Top, 0f, 1f - MinimumNormalizedSize);
        float width = Math.Clamp(settings.Width, MinimumNormalizedSize, 1f);
        float height = Math.Clamp(settings.Height, MinimumNormalizedSize, 1f);
        float right = Math.Clamp(left + width, left + MinimumNormalizedSize, 1f);
        float bottom = Math.Clamp(top + height, top + MinimumNormalizedSize, 1f);

        var sourceRect = new OutputRectF(
            left * sourceWidth,
            top * sourceHeight,
            right * sourceWidth,
            bottom * sourceHeight);

        if (!SourceViewportMapper.TryProjectSourceRectToCanvas(sourceRect, layoutPlan, out OutputRectF canvasRect))
            return null;

        return new FocusRegionResolvedRegion(
            SourceViewportMapper.ClampRectToViewport(sourceRect, layoutPlan.SourceViewportRect),
            canvasRect,
            Math.Clamp(settings.OutsideDimOpacity, 0f, 1f));
    }
}
