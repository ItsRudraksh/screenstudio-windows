using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Export;

public sealed record ContentMaskResolvedRegion(
    OutputRectF SourceRect,
    OutputRectF CanvasRect,
    float Opacity);

public static class ContentMaskResolver
{
    private const float MinimumNormalizedSize = 0.05f;

    public static ContentMaskResolvedRegion? Resolve(
        int sourceWidth,
        int sourceHeight,
        OutputLayoutPlan layoutPlan,
        ContentMaskSettings? settings)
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

        var screenRect = layoutPlan.ScreenRect;
        var canvasRect = new OutputRectF(
            screenRect.Left + (left * screenRect.Width),
            screenRect.Top + (top * screenRect.Height),
            screenRect.Left + (right * screenRect.Width),
            screenRect.Top + (bottom * screenRect.Height));

        return new ContentMaskResolvedRegion(
            sourceRect,
            canvasRect,
            Math.Clamp(settings.Opacity, 0f, 1f));
    }
}
