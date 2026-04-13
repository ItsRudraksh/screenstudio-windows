using ScreenStudio.Core.Compositing;
using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.PostProcessing;

namespace ScreenStudio.Core.Tests;

public sealed class FrameCompositorFocusRegionTests
{
    [Fact]
    public void ComposeFrame_FocusRegionDimsOnlyOutsideFocusedArea()
    {
        var settings = new ExportSettings
        {
            UseGradientBackground = false,
            BackgroundColor = 0xFF000000,
            Padding = 20,
            CornerRadius = 0f,
            ShadowBlurRadius = 0f,
            ShadowOpacity = 0f,
            ZoomEnabled = false,
            ClickIndicatorEnabled = false,
            KeyboardHudEnabled = false,
            WebcamPipEnabled = false,
            FocusRegion = new FocusRegionSettings
            {
                Enabled = true,
                Left = 0.25f,
                Top = 0.25f,
                Width = 0.5f,
                Height = 0.5f,
                OutsideDimOpacity = 0.5f,
            },
        };

        using var compositor = new FrameCompositor(100, 100, settings);
        byte[] source = CreateSolidBgraFrame(100, 100, 255, 255, 255, 255);
        byte[] output = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        compositor.ComposeFrame(
            source,
            new CursorPresentationState(50, 50, "arrow", 0f, false),
            new ZoomState(50, 50, 1f),
            ReadOnlySpan<ClickIndicatorState>.Empty,
            null,
            ReadOnlySpan<byte>.Empty,
            WebcamLayoutMode.PictureInPicture,
            output);

        var inside = GetPixel(output, compositor.CanvasWidth, 50, 50);
        var outside = GetPixel(output, compositor.CanvasWidth, 30, 30);
        var background = GetPixel(output, compositor.CanvasWidth, 5, 5);

        Assert.Equal((byte)255, inside.R);
        Assert.Equal((byte)255, inside.G);
        Assert.Equal((byte)255, inside.B);
        Assert.True(outside.R < inside.R);
        Assert.True(outside.G < inside.G);
        Assert.True(outside.B < inside.B);
        Assert.Equal((byte)0, background.R);
        Assert.Equal((byte)0, background.G);
        Assert.Equal((byte)0, background.B);
    }

    [Fact]
    public void ComposeFrame_DisabledFocusRegion_MatchesUnmodifiedScreenPixels()
    {
        var settings = new ExportSettings
        {
            UseGradientBackground = false,
            BackgroundColor = 0xFF000000,
            Padding = 20,
            CornerRadius = 0f,
            ShadowBlurRadius = 0f,
            ShadowOpacity = 0f,
            ZoomEnabled = false,
            ClickIndicatorEnabled = false,
            KeyboardHudEnabled = false,
            WebcamPipEnabled = false,
            FocusRegion = new FocusRegionSettings
            {
                Enabled = false,
                Left = 0.25f,
                Top = 0.25f,
                Width = 0.5f,
                Height = 0.5f,
                OutsideDimOpacity = 0.5f,
            },
        };

        using var compositor = new FrameCompositor(100, 100, settings);
        byte[] source = CreateSolidBgraFrame(100, 100, 220, 210, 200, 255);
        byte[] output = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        compositor.ComposeFrame(
            source,
            new CursorPresentationState(50, 50, "arrow", 0f, false),
            new ZoomState(50, 50, 1f),
            ReadOnlySpan<ClickIndicatorState>.Empty,
            null,
            ReadOnlySpan<byte>.Empty,
            WebcamLayoutMode.PictureInPicture,
            output);

        var sample = GetPixel(output, compositor.CanvasWidth, 30, 30);

        Assert.Equal((byte)220, sample.R);
        Assert.Equal((byte)210, sample.G);
        Assert.Equal((byte)200, sample.B);
    }

    private static byte[] CreateSolidBgraFrame(int width, int height, byte r, byte g, byte b, byte a)
    {
        byte[] pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = b;
            pixels[i + 1] = g;
            pixels[i + 2] = r;
            pixels[i + 3] = a;
        }

        return pixels;
    }

    private static (byte B, byte G, byte R, byte A) GetPixel(byte[] pixels, int width, int x, int y)
    {
        int index = ((y * width) + x) * 4;
        return (pixels[index], pixels[index + 1], pixels[index + 2], pixels[index + 3]);
    }
}
