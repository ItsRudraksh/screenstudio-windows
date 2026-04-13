using SkiaSharp;
using ScreenStudio.Core.Compositing;
using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.PostProcessing;

namespace ScreenStudio.Core.Tests;

public sealed class FrameCompositorBackgroundImageTests
{
    [Fact]
    public void ComposeFrame_BackgroundImageFit_DrawsImageAndPreservesLetterboxFallback()
    {
        using var temp = new TemporaryDirectory();
        string imagePath = Path.Combine(temp.Path, "background-fit.png");
        WriteTwoColorImage(imagePath);

        var settings = CreateImageBackgroundSettings(imagePath, BackgroundImageFitMode.Fit);
        using var compositor = new FrameCompositor(100, 100, settings);
        byte[] output = RenderTransparentFrame(compositor);

        var topBar = GetPixel(output, compositor.CanvasWidth, 70, 10);
        var leftImage = GetPixel(output, compositor.CanvasWidth, 10, 70);
        var rightImage = GetPixel(output, compositor.CanvasWidth, 130, 70);

        Assert.Equal((byte)0, topBar.R);
        Assert.Equal((byte)0, topBar.G);
        Assert.Equal((byte)0, topBar.B);

        Assert.True(leftImage.R > 200);
        Assert.True(leftImage.G < 50);
        Assert.True(leftImage.B < 50);

        Assert.True(rightImage.G > 200);
        Assert.True(rightImage.R < 50);
        Assert.True(rightImage.B < 50);
    }

    [Fact]
    public void ComposeFrame_BackgroundImageFill_CoversEntireCanvasWithoutLetterbox()
    {
        using var temp = new TemporaryDirectory();
        string imagePath = Path.Combine(temp.Path, "background-fill.png");
        WriteTwoColorImage(imagePath);

        var settings = CreateImageBackgroundSettings(imagePath, BackgroundImageFitMode.Fill);
        using var compositor = new FrameCompositor(100, 100, settings);
        byte[] output = RenderTransparentFrame(compositor);

        var leftImage = GetPixel(output, compositor.CanvasWidth, 10, 10);
        var rightImage = GetPixel(output, compositor.CanvasWidth, 130, 10);

        Assert.True(leftImage.R > 200);
        Assert.True(leftImage.G < 50);
        Assert.True(leftImage.B < 50);

        Assert.True(rightImage.G > 200);
        Assert.True(rightImage.R < 50);
        Assert.True(rightImage.B < 50);
    }

    [Fact]
    public void ComposeFrame_MissingBackgroundImage_FallsBackToConfiguredColorBackground()
    {
        var settings = CreateImageBackgroundSettings(
            Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png"),
            BackgroundImageFitMode.Fill);

        using var compositor = new FrameCompositor(100, 100, settings);
        byte[] output = RenderTransparentFrame(compositor);

        var fallback = GetPixel(output, compositor.CanvasWidth, 10, 10);

        Assert.Equal((byte)0, fallback.R);
        Assert.Equal((byte)0, fallback.G);
        Assert.Equal((byte)0, fallback.B);
    }

    private static ExportSettings CreateImageBackgroundSettings(string imagePath, BackgroundImageFitMode fitMode) => new()
    {
        BackgroundKind = BackgroundKind.Image,
        BackgroundImagePath = imagePath,
        BackgroundImageFitMode = fitMode,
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
        FocusRegion = new FocusRegionSettings { Enabled = false },
        ContentMask = new ContentMaskSettings { Enabled = false },
    };

    private static byte[] RenderTransparentFrame(FrameCompositor compositor)
    {
        byte[] source = new byte[100 * 100 * 4];
        byte[] output = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        compositor.ComposeFrame(
            source,
            new CursorPresentationState(-1000, -1000, "arrow", 0f, false),
            new ZoomState(50, 50, 1f),
            ReadOnlySpan<ClickIndicatorState>.Empty,
            null,
            ReadOnlySpan<byte>.Empty,
            WebcamLayoutMode.PictureInPicture,
            output);

        return output;
    }

    private static void WriteTwoColorImage(string path)
    {
        using var bitmap = new SKBitmap(100, 50, SKColorType.Bgra8888, SKAlphaType.Premul);

        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                bitmap.SetPixel(
                    x,
                    y,
                    x < bitmap.Width / 2
                        ? new SKColor(255, 0, 0, 255)
                        : new SKColor(0, 255, 0, 255));
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.OpenWrite(path);
        data.SaveTo(stream);
    }

    private static (byte B, byte G, byte R, byte A) GetPixel(byte[] pixels, int width, int x, int y)
    {
        int index = ((y * width) + x) * 4;
        return (pixels[index], pixels[index + 1], pixels[index + 2], pixels[index + 3]);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"screenstudio-tests-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch
            {
            }
        }
    }
}
