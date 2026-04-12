using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Export;

public static class OutputLayoutResolver
{
    public static OutputLayoutPlan Resolve(int sourceWidth, int sourceHeight, ExportSettings settings)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceHeight);
        ArgumentNullException.ThrowIfNull(settings);

        var platformDefaults = PlatformExportPresetResolver.Resolve(settings.PlatformExportPreset);
        var layoutPreset = settings.OutputLayoutPreset != OutputLayoutPreset.SourceDefault
            ? settings.OutputLayoutPreset
            : platformDefaults.LayoutPreset;
        var sourceViewportRect = SourceViewportMapper.ResolvePixelViewport(sourceWidth, sourceHeight, settings.CropRegion);
        var sourceViewportNormalizedRect = SourceViewportMapper.ResolveNormalizedViewport(settings.CropRegion);
        float viewportWidth = sourceViewportRect.Width;
        float viewportHeight = sourceViewportRect.Height;

        int padding = Math.Max(0, settings.Padding);
        int canvasWidth;
        int canvasHeight;

        if (settings.OutputWidth > 0 && settings.OutputHeight > 0)
        {
            canvasWidth = RoundUpToEven(settings.OutputWidth);
            canvasHeight = RoundUpToEven(settings.OutputHeight);
        }
        else if (platformDefaults.OutputWidth > 0 && platformDefaults.OutputHeight > 0)
        {
            canvasWidth = RoundUpToEven(platformDefaults.OutputWidth);
            canvasHeight = RoundUpToEven(platformDefaults.OutputHeight);
        }
        else if (layoutPreset == OutputLayoutPreset.Vertical9x16)
        {
            int portraitWidth = Math.Max(360, Math.Min((int)MathF.Round(viewportHeight), 1080));
            canvasWidth = RoundUpToEven(portraitWidth);
            canvasHeight = RoundUpToEven((int)MathF.Round(canvasWidth * (16f / 9f)));
        }
        else
        {
            canvasWidth = RoundUpToEven((int)MathF.Ceiling(viewportWidth) + (padding * 2));
            canvasHeight = RoundUpToEven((int)MathF.Ceiling(viewportHeight) + (padding * 2));
        }

        if (layoutPreset == OutputLayoutPreset.SourceDefault
            && settings.OutputWidth <= 0
            && settings.OutputHeight <= 0
            && platformDefaults.OutputWidth <= 0
            && platformDefaults.OutputHeight <= 0
            && sourceViewportNormalizedRect.Left == 0f
            && sourceViewportNormalizedRect.Top == 0f
            && sourceViewportNormalizedRect.Right == 1f
            && sourceViewportNormalizedRect.Bottom == 1f)
        {
            var legacyScreenRect = new OutputRectF(
                padding,
                padding,
                padding + sourceWidth,
                padding + sourceHeight);
            var legacySafeRect = new OutputRectF(
                padding,
                padding,
                canvasWidth - padding,
                canvasHeight - padding);

            return new OutputLayoutPlan(
                layoutPreset,
                canvasWidth,
                canvasHeight,
                legacyScreenRect,
                legacySafeRect,
                legacySafeRect,
                ScreenScale: 1f,
                SourceWidth: sourceWidth,
                SourceHeight: sourceHeight,
                SourceViewportRect: sourceViewportRect,
                SourceViewportNormalizedRect: sourceViewportNormalizedRect);
        }

        var fullSafeRect = new OutputRectF(
            padding,
            padding,
            Math.Max(padding + 1, canvasWidth - padding),
            Math.Max(padding + 1, canvasHeight - padding));

        if (layoutPreset == OutputLayoutPreset.Vertical9x16)
        {
            float topInset = Math.Max(24f, canvasHeight * 0.05f);
            float reservedOverlayHeight = Math.Max(220f, canvasHeight * 0.28f);
            var screenAvailableRect = new OutputRectF(
                fullSafeRect.Left,
                fullSafeRect.Top + topInset,
                fullSafeRect.Right,
                Math.Max(fullSafeRect.Top + topInset + 1f, fullSafeRect.Bottom - reservedOverlayHeight));

            var verticalScreenRect = FitRect(
                viewportWidth,
                viewportHeight,
                screenAvailableRect,
                anchorTop: true);

            float overlayTop = Math.Min(
                fullSafeRect.Bottom - 1f,
                Math.Max(verticalScreenRect.Bottom + Math.Max(16f, padding * 0.5f), fullSafeRect.Top));
            var overlaySafeRect = new OutputRectF(
                fullSafeRect.Left,
                overlayTop,
                fullSafeRect.Right,
                fullSafeRect.Bottom);

            float screenScale = verticalScreenRect.Width / viewportWidth;
            return new OutputLayoutPlan(
                layoutPreset,
                canvasWidth,
                canvasHeight,
                verticalScreenRect,
                overlaySafeRect,
                overlaySafeRect,
                screenScale,
                sourceWidth,
                sourceHeight,
                sourceViewportRect,
                sourceViewportNormalizedRect);
        }

        var defaultScreenRect = FitRect(
            viewportWidth,
            viewportHeight,
            fullSafeRect,
            anchorTop: false);
        return new OutputLayoutPlan(
            layoutPreset,
            canvasWidth,
            canvasHeight,
            defaultScreenRect,
            fullSafeRect,
            fullSafeRect,
            defaultScreenRect.Width / viewportWidth,
            sourceWidth,
            sourceHeight,
            sourceViewportRect,
            sourceViewportNormalizedRect);
    }

    private static OutputRectF FitRect(
        float sourceWidth,
        float sourceHeight,
        OutputRectF bounds,
        bool anchorTop)
    {
        float scale = MathF.Min(bounds.Width / sourceWidth, bounds.Height / sourceHeight);
        scale = MathF.Max(scale, 0.01f);

        float scaledWidth = sourceWidth * scale;
        float scaledHeight = sourceHeight * scale;
        float left = bounds.Left + ((bounds.Width - scaledWidth) * 0.5f);
        float top = anchorTop
            ? bounds.Top
            : bounds.Top + ((bounds.Height - scaledHeight) * 0.5f);

        return new OutputRectF(left, top, left + scaledWidth, top + scaledHeight);
    }

    private static int RoundUpToEven(int value) =>
        value % 2 == 0 ? value : value + 1;
}
