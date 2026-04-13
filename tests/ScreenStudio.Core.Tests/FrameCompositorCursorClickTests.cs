using SkiaSharp;
using ScreenStudio.Core.Compositing;
using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.PostProcessing;

namespace ScreenStudio.Core.Tests;

public sealed class FrameCompositorCursorClickTests
{
    [Theory]
    [InlineData(ClickIndicatorStyle.Ring)]
    [InlineData(ClickIndicatorStyle.Ripple)]
    [InlineData(ClickIndicatorStyle.Spotlight)]
    public void ComposeFrame_ClickIndicatorStyles_RenderVisibleOverlay(ClickIndicatorStyle style)
    {
        var settings = CreateBaseSettings();
        settings.ClickIndicatorEnabled = true;
        settings.ClickIndicatorStyle = style;

        using var compositor = new FrameCompositor(100, 100, settings);
        byte[] output = RenderFrame(
            compositor,
            new CursorPresentationState(-1000, -1000, "arrow", 0f, false),
            new[] { new ClickIndicatorState(50, 50, 0.55f) });

        int highlightedPixels = CountPixels(output, compositor.CanvasWidth, 20, 20, 60, 60, pixel => pixel.R > 40 && pixel.A > 0);
        Assert.True(highlightedPixels > 10, $"Expected visible click pixels for {style}, got {highlightedPixels}.");
    }

    [Fact]
    public void ComposeFrame_ClickIndicator_RendersWhenCursorIsHidden()
    {
        var settings = CreateBaseSettings();
        settings.ClickIndicatorEnabled = true;
        settings.ClickIndicatorStyle = ClickIndicatorStyle.Ring;

        using var compositor = new FrameCompositor(100, 100, settings);
        byte[] output = RenderFrame(
            compositor,
            new CursorPresentationState(50, 50, "arrow", 0f, false),
            new[] { new ClickIndicatorState(50, 50, 0.4f) });

        int highlightedPixels = CountPixels(output, compositor.CanvasWidth, 20, 20, 60, 60, pixel => pixel.R > 40 && pixel.A > 0);
        Assert.True(highlightedPixels > 10, $"Expected click indicator pixels while cursor is hidden, got {highlightedPixels}.");
    }

    [Fact]
    public void ComposeFrame_CustomCursorImage_RendersProvidedAsset()
    {
        using var temp = new TemporaryDirectory();
        string cursorPath = Path.Combine(temp.Path, "cursor.png");
        WriteSolidImage(cursorPath, new SKColor(0, 255, 0, 255));

        var settings = CreateBaseSettings();
        settings.CustomCursorImagePath = cursorPath;
        settings.CustomCursorHotspot = CustomCursorHotspotMode.TopLeft;

        using var compositor = new FrameCompositor(100, 100, settings);
        byte[] output = RenderFrame(
            compositor,
            new CursorPresentationState(10, 10, "arrow", 1f, true),
            ReadOnlySpan<ClickIndicatorState>.Empty);

        var pixel = GetPixel(output, compositor.CanvasWidth, 16, 16);
        Assert.True(pixel.G > 200);
        Assert.True(pixel.R < 50);
        Assert.True(pixel.B < 50);
    }

    [Fact]
    public void ComposeFrame_InvalidCustomCursorImage_FallsBackToBuiltInCursor()
    {
        var settings = CreateBaseSettings();
        settings.CustomCursorImagePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");

        using var compositor = new FrameCompositor(100, 100, settings);
        byte[] output = RenderFrame(
            compositor,
            new CursorPresentationState(10, 10, "arrow", 1f, true),
            ReadOnlySpan<ClickIndicatorState>.Empty);

        int brightPixels = CountPixels(output, compositor.CanvasWidth, 0, 0, 32, 32, pixel => pixel.R > 150 && pixel.G > 150 && pixel.B > 150);
        Assert.True(brightPixels > 10, $"Expected fallback built-in cursor pixels, got {brightPixels}.");
    }

    private static ExportSettings CreateBaseSettings() => new()
    {
        Padding = 0,
        CornerRadius = 0f,
        ShadowBlurRadius = 0f,
        ShadowOpacity = 0f,
        UseGradientBackground = false,
        BackgroundColor = 0xFF000000,
        ZoomEnabled = false,
        KeyboardHudEnabled = false,
        WebcamPipEnabled = false,
        FocusRegion = new FocusRegionSettings { Enabled = false },
        ContentMask = new ContentMaskSettings { Enabled = false },
    };

    private static byte[] RenderFrame(
        FrameCompositor compositor,
        CursorPresentationState cursor,
        ReadOnlySpan<ClickIndicatorState> clicks)
    {
        byte[] source = new byte[100 * 100 * 4];
        byte[] output = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        compositor.ComposeFrame(
            source,
            cursor,
            new ZoomState(50, 50, 1f),
            clicks,
            null,
            ReadOnlySpan<byte>.Empty,
            WebcamLayoutMode.PictureInPicture,
            output);

        return output;
    }

    private static void WriteSolidImage(string path, SKColor color)
    {
        using var bitmap = new SKBitmap(16, 16, SKColorType.Bgra8888, SKAlphaType.Premul);
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                bitmap.SetPixel(x, y, color);
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.OpenWrite(path);
        data.SaveTo(stream);
    }

    private static int CountPixels(
        byte[] pixels,
        int width,
        int left,
        int top,
        int regionWidth,
        int regionHeight,
        Func<(byte B, byte G, byte R, byte A), bool> predicate)
    {
        int count = 0;
        for (int y = top; y < top + regionHeight; y++)
        {
            for (int x = left; x < left + regionWidth; x++)
            {
                if (predicate(GetPixel(pixels, width, x, y)))
                    count++;
            }
        }

        return count;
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
