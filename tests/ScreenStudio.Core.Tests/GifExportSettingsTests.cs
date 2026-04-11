using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Tests;

public class GifExportSettingsTests
{
    [Fact]
    public void ExportSettings_Defaults_IncludeGifDefaults()
    {
        var settings = new ExportSettings();

        Assert.NotNull(settings.Gif);
        Assert.Equal(12, settings.Gif.Fps);
        Assert.Equal(640, settings.Gif.MaxWidth);
        Assert.Equal(GifDitherMode.Bayer, settings.Gif.DitherMode);
        Assert.True(settings.Gif.LoopForever);
    }

    [Fact]
    public void ExportRenderPlanResolver_Gif_UsesGifFps()
    {
        var settings = new ExportSettings
        {
            OutputFormat = ExportFormat.Gif,
            OutputFps = 60,
            Gif = new GifExportSettings
            {
                Fps = 10,
                MaxWidth = 480,
            },
        };

        var plan = ExportRenderPlanResolver.Resolve(settings, sourceFps: 60);

        Assert.True(plan.IsGif);
        Assert.Equal(10, plan.RenderFps);
    }

    [Fact]
    public void ExportRenderPlanResolver_Mp4_UsesOutputFpsOverride()
    {
        var settings = new ExportSettings
        {
            OutputFormat = ExportFormat.Mp4,
            OutputFps = 30,
        };

        var plan = ExportRenderPlanResolver.Resolve(settings, sourceFps: 60);

        Assert.False(plan.IsGif);
        Assert.Equal(30, plan.RenderFps);
    }

    [Fact]
    public void ExportRenderPlanResolver_Mp4_FallsBackToSourceFps()
    {
        var settings = new ExportSettings
        {
            OutputFormat = ExportFormat.Mp4,
            OutputFps = 0,
        };

        var plan = ExportRenderPlanResolver.Resolve(settings, sourceFps: 24);

        Assert.False(plan.IsGif);
        Assert.Equal(24, plan.RenderFps);
    }
}
