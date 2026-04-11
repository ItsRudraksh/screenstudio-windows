using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Export;

public sealed record ExportRenderPlan(
    int RenderFps,
    bool IsGif,
    int OutputWidth,
    int OutputHeight,
    OutputLayoutPreset LayoutPreset,
    OutputLayoutPlan LayoutPlan);

public static class ExportRenderPlanResolver
{
    public static ExportRenderPlan Resolve(
        ExportSettings settings,
        int sourceFps,
        int sourceWidth,
        int sourceHeight)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var platformDefaults = PlatformExportPresetResolver.Resolve(settings.PlatformExportPreset);
        var layoutPlan = OutputLayoutResolver.Resolve(sourceWidth, sourceHeight, settings);

        if (settings.OutputFormat == ExportFormat.Gif)
        {
            int gifFps = settings.Gif?.Fps ?? 12;
            if (gifFps <= 0)
                gifFps = 12;

            return new ExportRenderPlan(
                gifFps,
                IsGif: true,
                OutputWidth: layoutPlan.CanvasWidth,
                OutputHeight: layoutPlan.CanvasHeight,
                LayoutPreset: layoutPlan.LayoutPreset,
                LayoutPlan: layoutPlan);
        }

        int renderFps = settings.OutputFps > 0
            ? settings.OutputFps
            : platformDefaults.OutputFps > 0
                ? platformDefaults.OutputFps
                : sourceFps;
        if (renderFps <= 0)
            renderFps = 60;

        return new ExportRenderPlan(
            renderFps,
            IsGif: false,
            OutputWidth: layoutPlan.CanvasWidth,
            OutputHeight: layoutPlan.CanvasHeight,
            LayoutPreset: layoutPlan.LayoutPreset,
            LayoutPlan: layoutPlan);
    }
}
