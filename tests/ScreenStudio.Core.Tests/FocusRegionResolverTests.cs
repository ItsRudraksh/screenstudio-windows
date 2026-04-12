using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Tests;

public sealed class FocusRegionResolverTests
{
    [Fact]
    public void Resolve_SourceDefault_MapsNormalizedRegionIntoLegacyScreenRect()
    {
        var settings = new ExportSettings
        {
            Padding = 80,
            OutputLayoutPreset = OutputLayoutPreset.SourceDefault,
            FocusRegion = new FocusRegionSettings
            {
                Enabled = true,
                Left = 0.25f,
                Top = 0.25f,
                Width = 0.5f,
                Height = 0.5f,
                OutsideDimOpacity = 0.4f,
            },
        };

        var layoutPlan = OutputLayoutResolver.Resolve(1920, 1080, settings);
        var resolved = FocusRegionResolver.Resolve(1920, 1080, layoutPlan, settings.FocusRegion);

        Assert.NotNull(resolved);
        Assert.Equal(480f, resolved!.SourceRect.Left);
        Assert.Equal(270f, resolved.SourceRect.Top);
        Assert.Equal(1440f, resolved.SourceRect.Right);
        Assert.Equal(810f, resolved.SourceRect.Bottom);
        Assert.Equal(560f, resolved.CanvasRect.Left);
        Assert.Equal(350f, resolved.CanvasRect.Top);
        Assert.Equal(1520f, resolved.CanvasRect.Right);
        Assert.Equal(890f, resolved.CanvasRect.Bottom);
        Assert.Equal(0.4f, resolved.OutsideDimOpacity);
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
            FocusRegion = new FocusRegionSettings
            {
                Enabled = true,
                Left = 0.1f,
                Top = 0.2f,
                Width = 0.7f,
                Height = 0.5f,
            },
        };

        var layoutPlan = OutputLayoutResolver.Resolve(1920, 1080, settings);
        var resolved = FocusRegionResolver.Resolve(1920, 1080, layoutPlan, settings.FocusRegion);

        Assert.NotNull(resolved);
        Assert.True(resolved!.CanvasRect.Left >= layoutPlan.ScreenRect.Left);
        Assert.True(resolved.CanvasRect.Top >= layoutPlan.ScreenRect.Top);
        Assert.True(resolved.CanvasRect.Right <= layoutPlan.ScreenRect.Right);
        Assert.True(resolved.CanvasRect.Bottom <= layoutPlan.ScreenRect.Bottom);
    }

    [Fact]
    public void Resolve_ClampsOversizedRegion_ToValidBounds()
    {
        var settings = new FocusRegionSettings
        {
            Enabled = true,
            Left = 0.9f,
            Top = 0.92f,
            Width = 0.5f,
            Height = 0.4f,
            OutsideDimOpacity = 1.5f,
        };

        var layoutPlan = new OutputLayoutPlan(
            OutputLayoutPreset.SourceDefault,
            200,
            200,
            new OutputRectF(20, 20, 180, 180),
            new OutputRectF(20, 20, 180, 180),
            new OutputRectF(20, 20, 180, 180),
            1f);

        var resolved = FocusRegionResolver.Resolve(100, 100, layoutPlan, settings);

        Assert.NotNull(resolved);
        Assert.True(resolved!.SourceRect.Width >= 5f);
        Assert.True(resolved.SourceRect.Height >= 5f);
        Assert.True(resolved.CanvasRect.Right <= layoutPlan.ScreenRect.Right);
        Assert.True(resolved.CanvasRect.Bottom <= layoutPlan.ScreenRect.Bottom);
        Assert.Equal(1f, resolved.OutsideDimOpacity);
    }

    [Fact]
    public void Resolve_DisabledFocusRegion_ReturnsNull()
    {
        var layoutPlan = new OutputLayoutPlan(
            OutputLayoutPreset.SourceDefault,
            200,
            200,
            new OutputRectF(20, 20, 180, 180),
            new OutputRectF(20, 20, 180, 180),
            new OutputRectF(20, 20, 180, 180),
            1f);

        Assert.Null(FocusRegionResolver.Resolve(100, 100, layoutPlan, new FocusRegionSettings()));
    }
}
