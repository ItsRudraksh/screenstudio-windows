using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Tests;

public sealed class ContentMaskResolverTests
{
    [Fact]
    public void Resolve_SourceDefault_MapsNormalizedRegionIntoLegacyScreenRect()
    {
        var settings = new ExportSettings
        {
            Padding = 80,
            OutputLayoutPreset = OutputLayoutPreset.SourceDefault,
            ContentMask = new ContentMaskSettings
            {
                Enabled = true,
                Left = 0.2f,
                Top = 0.3f,
                Width = 0.4f,
                Height = 0.2f,
                Opacity = 0.85f,
            },
        };

        var layoutPlan = OutputLayoutResolver.Resolve(1920, 1080, settings);
        var resolved = ContentMaskResolver.Resolve(1920, 1080, layoutPlan, settings.ContentMask);

        Assert.NotNull(resolved);
        Assert.Equal(384f, resolved!.SourceRect.Left);
        Assert.Equal(324f, resolved.SourceRect.Top);
        Assert.Equal(1152f, resolved.SourceRect.Right);
        Assert.Equal(540f, resolved.SourceRect.Bottom);
        Assert.Equal(464f, resolved.CanvasRect.Left);
        Assert.Equal(404f, resolved.CanvasRect.Top);
        Assert.Equal(1232f, resolved.CanvasRect.Right);
        Assert.Equal(620f, resolved.CanvasRect.Bottom);
        Assert.Equal(0.85f, resolved.Opacity);
    }

    [Fact]
    public void Resolve_VerticalLayout_MapsRegionInsideResolvedScreenRect()
    {
        var settings = new ExportSettings
        {
            Padding = 80,
            OutputLayoutPreset = OutputLayoutPreset.Vertical9x16,
            OutputWidth = 1080,
            OutputHeight = 1920,
            ContentMask = new ContentMaskSettings
            {
                Enabled = true,
                Left = 0.12f,
                Top = 0.15f,
                Width = 0.4f,
                Height = 0.45f,
            },
        };

        var layoutPlan = OutputLayoutResolver.Resolve(1920, 1080, settings);
        var resolved = ContentMaskResolver.Resolve(1920, 1080, layoutPlan, settings.ContentMask);

        Assert.NotNull(resolved);
        Assert.True(resolved!.CanvasRect.Left >= layoutPlan.ScreenRect.Left);
        Assert.True(resolved.CanvasRect.Top >= layoutPlan.ScreenRect.Top);
        Assert.True(resolved.CanvasRect.Right <= layoutPlan.ScreenRect.Right);
        Assert.True(resolved.CanvasRect.Bottom <= layoutPlan.ScreenRect.Bottom);
    }

    [Fact]
    public void Resolve_ClampsOversizedRegion_ToValidBounds()
    {
        var settings = new ContentMaskSettings
        {
            Enabled = true,
            Left = 0.94f,
            Top = 0.93f,
            Width = 0.5f,
            Height = 0.6f,
            Opacity = 1.4f,
        };

        var layoutPlan = new OutputLayoutPlan(
            OutputLayoutPreset.SourceDefault,
            200,
            200,
            new OutputRectF(20, 20, 180, 180),
            new OutputRectF(20, 20, 180, 180),
            new OutputRectF(20, 20, 180, 180),
            1f,
            100,
            100,
            new OutputRectF(0, 0, 100, 100),
            new OutputRectF(0, 0, 1, 1));

        var resolved = ContentMaskResolver.Resolve(100, 100, layoutPlan, settings);

        Assert.NotNull(resolved);
        Assert.True(resolved!.SourceRect.Width >= 5f);
        Assert.True(resolved.SourceRect.Height >= 5f);
        Assert.True(resolved.CanvasRect.Right <= layoutPlan.ScreenRect.Right);
        Assert.True(resolved.CanvasRect.Bottom <= layoutPlan.ScreenRect.Bottom);
        Assert.Equal(1f, resolved.Opacity);
    }

    [Fact]
    public void Resolve_DisabledMask_ReturnsNull()
    {
        var layoutPlan = new OutputLayoutPlan(
            OutputLayoutPreset.SourceDefault,
            200,
            200,
            new OutputRectF(20, 20, 180, 180),
            new OutputRectF(20, 20, 180, 180),
            new OutputRectF(20, 20, 180, 180),
            1f,
            100,
            100,
            new OutputRectF(0, 0, 100, 100),
            new OutputRectF(0, 0, 1, 1));

        Assert.Null(ContentMaskResolver.Resolve(100, 100, layoutPlan, new ContentMaskSettings()));
    }

    [Fact]
    public void Resolve_CropViewport_IntersectsMaskBeforeCanvasProjection()
    {
        var settings = new ExportSettings
        {
            Padding = 40,
            OutputLayoutPreset = OutputLayoutPreset.SourceDefault,
            CropRegion = new CropRegionSettings
            {
                Enabled = true,
                Left = 0.2f,
                Top = 0.1f,
                Width = 0.5f,
                Height = 0.6f,
            },
            ContentMask = new ContentMaskSettings
            {
                Enabled = true,
                Left = 0.1f,
                Top = 0.2f,
                Width = 0.4f,
                Height = 0.4f,
                Opacity = 0.9f,
            },
        };

        var layoutPlan = OutputLayoutResolver.Resolve(200, 100, settings);
        var resolved = ContentMaskResolver.Resolve(200, 100, layoutPlan, settings.ContentMask);

        Assert.NotNull(resolved);
        Assert.Equal(40f, resolved!.SourceRect.Left);
        Assert.Equal(20f, resolved.SourceRect.Top);
        Assert.Equal(100f, resolved.SourceRect.Right);
        Assert.InRange(resolved.SourceRect.Bottom, 59.999f, 60.001f);
        Assert.Equal(layoutPlan.ScreenRect.Left, resolved.CanvasRect.Left);
        Assert.True(resolved.CanvasRect.Right > resolved.CanvasRect.Left);
        Assert.Equal(0.9f, resolved.Opacity);
    }
}
