using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Export;

internal sealed record ExportRenderPlan(
    int RenderFps,
    bool IsGif);

internal static class ExportRenderPlanResolver
{
    public static ExportRenderPlan Resolve(ExportSettings settings, int sourceFps)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.OutputFormat == ExportFormat.Gif)
        {
            int gifFps = settings.Gif?.Fps ?? 12;
            if (gifFps <= 0)
                gifFps = 12;

            return new ExportRenderPlan(gifFps, IsGif: true);
        }

        int renderFps = settings.OutputFps > 0 ? settings.OutputFps : sourceFps;
        if (renderFps <= 0)
            renderFps = 60;

        return new ExportRenderPlan(renderFps, IsGif: false);
    }
}
