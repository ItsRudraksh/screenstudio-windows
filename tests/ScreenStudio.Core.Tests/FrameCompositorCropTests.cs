using ScreenStudio.Core.Compositing;
using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.PostProcessing;

namespace ScreenStudio.Core.Tests;

public sealed class FrameCompositorCropTests
{
    [Fact]
    public void ComposeFrame_CropRegion_DrawsOnlyViewportSourcePixels()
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
            CropRegion = new CropRegionSettings
            {
                Enabled = true,
                Left = 0.5f,
                Top = 0f,
                Width = 0.5f,
                Height = 1f,
            },
        };

        using var compositor = new FrameCompositor(100, 100, settings);
        byte[] source = CreateSplitBgraFrame(100, 100, leftR: 0, leftG: 0, leftB: 255, rightR: 255, rightG: 0, rightB: 0);
        byte[] output = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        compositor.ComposeFrame(
            source,
            new CursorPresentationState(50, 50, "arrow", 0f, false),
            new ZoomState(75, 50, 1f),
            ReadOnlySpan<ClickIndicatorState>.Empty,
            null,
            ReadOnlySpan<byte>.Empty,
            WebcamLayoutMode.PictureInPicture,
            output);

        var sample = GetPixel(output, compositor.CanvasWidth, 45, 70);
        Assert.Equal((byte)255, sample.R);
        Assert.Equal((byte)0, sample.G);
        Assert.Equal((byte)0, sample.B);
    }

    [Fact]
    public void ComposeFrame_CropRegion_HidesContentMaskOutsideViewport()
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
            CropRegion = new CropRegionSettings
            {
                Enabled = true,
                Left = 0.5f,
                Top = 0f,
                Width = 0.5f,
                Height = 1f,
            },
            ContentMask = new ContentMaskSettings
            {
                Enabled = true,
                Left = 0.1f,
                Top = 0.1f,
                Width = 0.2f,
                Height = 0.2f,
                Opacity = 1f,
            },
        };

        using var compositor = new FrameCompositor(100, 100, settings);
        byte[] source = CreateSolidBgraFrame(100, 100, 220, 210, 200, 255);
        byte[] output = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        compositor.ComposeFrame(
            source,
            new CursorPresentationState(75, 50, "arrow", 0f, false),
            new ZoomState(75, 50, 1f),
            ReadOnlySpan<ClickIndicatorState>.Empty,
            null,
            ReadOnlySpan<byte>.Empty,
            WebcamLayoutMode.PictureInPicture,
            output);

        var visibleSample = GetPixel(output, compositor.CanvasWidth, 45, 70);
        Assert.Equal((byte)220, visibleSample.R);
        Assert.Equal((byte)210, visibleSample.G);
        Assert.Equal((byte)200, visibleSample.B);
    }

    private static byte[] CreateSplitBgraFrame(
        int width,
        int height,
        byte leftR,
        byte leftG,
        byte leftB,
        byte rightR,
        byte rightG,
        byte rightB)
    {
        byte[] pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                bool isRightHalf = x >= width / 2;
                int index = ((y * width) + x) * 4;
                pixels[index] = isRightHalf ? rightB : leftB;
                pixels[index + 1] = isRightHalf ? rightG : leftG;
                pixels[index + 2] = isRightHalf ? rightR : leftR;
                pixels[index + 3] = 255;
            }
        }

        return pixels;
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
