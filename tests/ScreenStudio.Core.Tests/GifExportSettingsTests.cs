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

        var plan = ExportRenderPlanResolver.Resolve(settings, sourceFps: 60, sourceWidth: 1920, sourceHeight: 1080);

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

        var plan = ExportRenderPlanResolver.Resolve(settings, sourceFps: 60, sourceWidth: 1920, sourceHeight: 1080);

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

        var plan = ExportRenderPlanResolver.Resolve(settings, sourceFps: 24, sourceWidth: 1920, sourceHeight: 1080);

        Assert.False(plan.IsGif);
        Assert.Equal(24, plan.RenderFps);
    }

    [Fact]
    public void ExportRenderPlanResolver_Gif_PreservesVerticalLayout()
    {
        var settings = new ExportSettings
        {
            OutputFormat = ExportFormat.Gif,
            OutputLayoutPreset = OutputLayoutPreset.Vertical9x16,
            OutputWidth = 1080,
            OutputHeight = 1920,
            Gif = new GifExportSettings
            {
                Fps = 12,
                MaxWidth = 640,
            },
        };

        var plan = ExportRenderPlanResolver.Resolve(settings, sourceFps: 60, sourceWidth: 1920, sourceHeight: 1080);

        Assert.True(plan.IsGif);
        Assert.Equal(1080, plan.OutputWidth);
        Assert.Equal(1920, plan.OutputHeight);
        Assert.Equal(OutputLayoutPreset.Vertical9x16, plan.LayoutPreset);
    }

    [Fact]
    public void ExportRenderPlanResolver_PlatformPreset_MapsDefaultLayoutAndFps()
    {
        var settings = new ExportSettings
        {
            PlatformExportPreset = PlatformExportPreset.Shorts,
            OutputLayoutPreset = OutputLayoutPreset.SourceDefault,
            OutputFps = 0,
            OutputWidth = 0,
            OutputHeight = 0,
            OutputFormat = ExportFormat.Mp4,
        };

        var plan = ExportRenderPlanResolver.Resolve(settings, sourceFps: 60, sourceWidth: 1920, sourceHeight: 1080);

        Assert.False(plan.IsGif);
        Assert.Equal(30, plan.RenderFps);
        Assert.Equal(OutputLayoutPreset.Vertical9x16, plan.LayoutPreset);
        Assert.Equal(1080, plan.OutputWidth);
        Assert.Equal(1920, plan.OutputHeight);
    }
}
