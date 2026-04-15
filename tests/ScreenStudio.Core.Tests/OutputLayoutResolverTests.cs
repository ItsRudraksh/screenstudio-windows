using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Tests;

public class OutputLayoutResolverTests
{
    [Fact]
    public void Resolve_SourceDefault_KeepsLegacyCanvasAndScreenRect()
    {
        var settings = new ExportSettings
        {
            Padding = 80,
            OutputLayoutPreset = OutputLayoutPreset.SourceDefault,
            PlatformExportPreset = PlatformExportPreset.Custom,
            OutputWidth = 0,
            OutputHeight = 0,
        };

        var plan = OutputLayoutResolver.Resolve(1920, 1080, settings);

        Assert.Equal(OutputLayoutPreset.SourceDefault, plan.LayoutPreset);
        Assert.Equal(2080, plan.CanvasWidth);
        Assert.Equal(1240, plan.CanvasHeight);
        Assert.Equal(80f, plan.ScreenRect.Left);
        Assert.Equal(80f, plan.ScreenRect.Top);
        Assert.Equal(2000f, plan.ScreenRect.Right);
        Assert.Equal(1160f, plan.ScreenRect.Bottom);
        Assert.Equal(1f, plan.ScreenScale);
        Assert.Equal(new OutputRectF(0, 0, 1920, 1080), plan.SourceViewportRect);
        Assert.Equal(new OutputRectF(0, 0, 1, 1), plan.SourceViewportNormalizedRect);
    }

    [Fact]
    public void Resolve_VerticalLayout_ProducesPortraitCanvasAndFittedScreenRect()
    {
        var settings = new ExportSettings
        {
            Padding = 80,
            OutputLayoutPreset = OutputLayoutPreset.Vertical9x16,
            OutputWidth = 1080,
            OutputHeight = 1920,
        };

        var plan = OutputLayoutResolver.Resolve(1920, 1080, settings);

        Assert.Equal(OutputLayoutPreset.Vertical9x16, plan.LayoutPreset);
        Assert.Equal(1080, plan.CanvasWidth);
        Assert.Equal(1920, plan.CanvasHeight);
        Assert.True(plan.ScreenRect.Width <= plan.CanvasWidth);
        Assert.True(plan.ScreenRect.Height < plan.CanvasHeight);
        Assert.True(plan.ScreenRect.Top >= settings.Padding);
        Assert.True(plan.WebcamSafeRect.Top >= plan.ScreenRect.Bottom);
        Assert.True(plan.KeyboardHudSafeRect.Top >= plan.ScreenRect.Bottom);
    }

    [Fact]
    public void Resolve_ExplicitDimensions_OverridePresetDefaults()
    {
        var settings = new ExportSettings
        {
            PlatformExportPreset = PlatformExportPreset.Shorts,
            OutputLayoutPreset = OutputLayoutPreset.SourceDefault,
            OutputWidth = 720,
            OutputHeight = 1280,
        };

        var plan = OutputLayoutResolver.Resolve(1920, 1080, settings);

        Assert.Equal(720, plan.CanvasWidth);
        Assert.Equal(1280, plan.CanvasHeight);
    }

    [Fact]
    public void Resolve_CustomSquareDimensions_StayAuthoritativeAcrossLayouts()
    {
        var settings = new ExportSettings
        {
            PlatformExportPreset = PlatformExportPreset.Custom,
            OutputLayoutPreset = OutputLayoutPreset.Vertical9x16,
            OutputWidth = 1440,
            OutputHeight = 1440,
        };

        var plan = OutputLayoutResolver.Resolve(1920, 1080, settings);

        Assert.Equal(1440, plan.CanvasWidth);
        Assert.Equal(1440, plan.CanvasHeight);
    }

    [Fact]
    public void Resolve_SourceDefaultCrop_FitsUsingViewportAspectRatio()
    {
        var settings = new ExportSettings
        {
            Padding = 80,
            OutputLayoutPreset = OutputLayoutPreset.SourceDefault,
            CropRegion = new CropRegionSettings
            {
                Enabled = true,
                Left = 0.25f,
                Top = 0.1f,
                Width = 0.5f,
                Height = 0.5f,
            },
        };

        var plan = OutputLayoutResolver.Resolve(1920, 1080, settings);

        Assert.Equal(1120, plan.CanvasWidth);
        Assert.Equal(700, plan.CanvasHeight);
        Assert.Equal(new OutputRectF(480f, 108f, 1440f, 648f), plan.SourceViewportRect);
        Assert.Equal(new OutputRectF(0.25f, 0.1f, 0.75f, 0.6f), plan.SourceViewportNormalizedRect);
        Assert.Equal(1f, plan.ScreenScale, 3);
    }

    [Fact]
    public void Resolve_VerticalLayoutWithCrop_UsesViewportForScreenScaleAndSafeAreas()
    {
        var settings = new ExportSettings
        {
            Padding = 80,
            OutputLayoutPreset = OutputLayoutPreset.Vertical9x16,
            OutputWidth = 1080,
            OutputHeight = 1920,
            CropRegion = new CropRegionSettings
            {
                Enabled = true,
                Left = 0.25f,
                Top = 0f,
                Width = 0.5f,
                Height = 1f,
            },
        };

        var plan = OutputLayoutResolver.Resolve(1920, 1080, settings);

        Assert.Equal(960f, plan.SourceViewportRect.Width);
        Assert.Equal(1080f, plan.SourceViewportRect.Height);
        Assert.True(plan.ScreenRect.Width <= plan.CanvasWidth);
        Assert.True(plan.ScreenRect.Height < plan.CanvasHeight);
        Assert.True(plan.ScreenScale > 0f);
        Assert.True(plan.WebcamSafeRect.Top >= plan.ScreenRect.Bottom);
        Assert.True(plan.KeyboardHudSafeRect.Top >= plan.ScreenRect.Bottom);
    }
}
