using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.PostProcessing;

internal static class ManualZoomWindowCompiler
{
    public static List<ZoomWindowData> Compile(
        ManualZoomDocument document,
        ExportSettings settings,
        int sourceWidth,
        int sourceHeight)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.ZoomEnabled || document.Regions.Count == 0)
            return [];

        var windows = new List<ZoomWindowData>();
        foreach (var region in document.Regions)
        {
            if (!region.Enabled)
                continue;

            float focusX = (region.Left + region.Width / 2f) * sourceWidth;
            float focusY = (region.Top + region.Height / 2f) * sourceHeight;
            float zoomLevel = region.ZoomLevelOverride ?? settings.ZoomLevel;

            var window = ZoomWindowData.CreateFromActiveSpan(
                region.EditedStartMs,
                region.EditedEndMs,
                ZoomKeyframeGenerator.ResolveTransitionDurationMs(settings),
                zoomLevel,
                [new ZoomFocusPoint(region.EditedStartMs, focusX, focusY)]);
            window.AnimationStyle = settings.ZoomAnimationStyle;
            windows.Add(window);
        }

        return windows;
    }
}
