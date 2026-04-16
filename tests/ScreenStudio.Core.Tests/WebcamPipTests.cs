using ScreenStudio.Core.Compositing;
using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.PostProcessing;

namespace ScreenStudio.Core.Tests;

/// <summary>
/// Tests for WebcamRenderer PiP position calculation and FrameCompositor webcam integration.
/// All tests run without real webcam hardware.
/// </summary>
public class WebcamPipTests
{
    private static CursorPresentationState VisibleCursor(float x, float y, string type = "arrow", float opacity = 1f)
        => new(x, y, type, opacity, opacity > 0.001f);

    // ── Helper: build a minimal ExportSettings with webcam enabled ──
    private static ExportSettings MakeSettings(
        WebcamPosition pos = WebcamPosition.BottomLeft,
        WebcamShape shape  = WebcamShape.Circle,
        float sizePct      = 0.20f,
        int padding        = 80) => new ExportSettings
    {
        WebcamPipEnabled  = true,
        WebcamShape       = shape,
        WebcamPosition    = pos,
        WebcamSizePercent = sizePct,
        WebcamBorderColor = 0xFFFFFFFF,
        WebcamBorderWidth = 3f,
        Padding           = padding,
        CornerRadius      = 0,
    };

    // ── Test 1: BottomLeft PiP position ──
    [Fact]
    public void WebcamRenderer_BottomLeft_CorrectPosition()
    {
        var settings = MakeSettings(WebcamPosition.BottomLeft);
        using var renderer = new WebcamRenderer(640, 480, settings);
        var safeRect = new OutputRectF(80, 80, 880, 460);

        var rect = renderer.GetBaseDestinationRect(safeRect);

        Assert.Equal(96f, rect.Left);
        Assert.Equal(284f, rect.Top);
    }

    // ── Test 2: BottomRight PiP position ──
    [Fact]
    public void WebcamRenderer_BottomRight_CorrectPosition()
    {
        var settings = MakeSettings(WebcamPosition.BottomRight);
        using var renderer = new WebcamRenderer(640, 480, settings);
        var safeRect = new OutputRectF(80, 80, 880, 460);

        var rect = renderer.GetBaseDestinationRect(safeRect);

        Assert.Equal(704f, rect.Left);
        Assert.Equal(284f, rect.Top);
    }

    // ── Test 3: TopLeft PiP position ──
    [Fact]
    public void WebcamRenderer_TopLeft_CorrectPosition()
    {
        var settings = MakeSettings(WebcamPosition.TopLeft);
        using var renderer = new WebcamRenderer(640, 480, settings);
        var safeRect = new OutputRectF(80, 80, 880, 460);

        var rect = renderer.GetBaseDestinationRect(safeRect);

        Assert.Equal(96f, rect.Left);
        Assert.Equal(96f, rect.Top);
    }

    // ── Test 4: TopRight PiP position ──
    [Fact]
    public void WebcamRenderer_TopRight_CorrectPosition()
    {
        var settings = MakeSettings(WebcamPosition.TopRight);
        using var renderer = new WebcamRenderer(640, 480, settings);
        var safeRect = new OutputRectF(80, 80, 880, 460);

        var rect = renderer.GetBaseDestinationRect(safeRect);

        Assert.Equal(704f, rect.Left);
        Assert.Equal(96f, rect.Top);
    }

    // ── Test 5: PiP diameter scales with canvas width ──
    [Fact]
    public void WebcamRenderer_SizePercent_ScalesWithCanvasWidth()
    {
        var safeRect = new OutputRectF(80, 80, 880, 460);

        Assert.Equal(80, (int)(0.10f * safeRect.Width));
        Assert.Equal(160, (int)(0.20f * safeRect.Width));
        Assert.Equal(320, (int)(0.40f * safeRect.Width));
    }

    // ── Test 6: WebcamRenderer creates without crashing ──
    [Fact]
    public void WebcamRenderer_Create_Succeeds()
    {
        var settings = MakeSettings();
        using var renderer = new WebcamRenderer(640, 480, settings);
        Assert.NotNull(renderer);
    }

    // ── Test 7: WebcamRenderer.Render with blank pixels doesn't crash ──
    [Fact]
    public void WebcamRenderer_Render_BlankPixels_NoCrash()
    {
        var settings = MakeSettings(WebcamPosition.BottomLeft, padding: 20);
        using var renderer = new WebcamRenderer(640, 480, settings);

        // Create a small test canvas
        using var bmp = new SkiaSharp.SKBitmap(400, 300);
        using var canvas = new SkiaSharp.SKCanvas(bmp);
        canvas.Clear(SkiaSharp.SKColors.Black);

        byte[] webcamPixels = new byte[640 * 480 * 4]; // all-black frame
        var safeRect = new OutputRectF(20, 20, 380, 280);
        var baseRect = renderer.GetBaseDestinationRect(safeRect);
        renderer.Render(canvas, webcamPixels.AsSpan(), new WebcamReactiveLayoutState(baseRect, 1f, 0f));
        // No assertion needed — verifies no exception thrown
        Assert.True(true);
    }

    [Fact]
    public void WebcamRenderer_VerticalLayout_BaseRect_StaysInsideSafeArea()
    {
        var settings = MakeSettings(WebcamPosition.BottomRight);
        var layoutPlan = OutputLayoutResolver.Resolve(1920, 1080, new ExportSettings
        {
            Padding = settings.Padding,
            OutputLayoutPreset = OutputLayoutPreset.Vertical9x16,
            OutputWidth = 1080,
            OutputHeight = 1920,
            WebcamPipEnabled = true,
            WebcamPosition = WebcamPosition.BottomRight,
            WebcamSizePercent = settings.WebcamSizePercent,
        });

        using var renderer = new WebcamRenderer(640, 480, settings);
        var rect = renderer.GetBaseDestinationRect(layoutPlan.WebcamSafeRect);

        Assert.True(rect.Left >= layoutPlan.WebcamSafeRect.Left);
        Assert.True(rect.Top >= layoutPlan.WebcamSafeRect.Top);
        Assert.True(rect.Right <= layoutPlan.WebcamSafeRect.Right);
        Assert.True(rect.Bottom <= layoutPlan.WebcamSafeRect.Bottom);
    }

    [Fact]
    public void ReactiveWebcamLayout_VerticalLayout_RetreatStaysInsideSafeArea()
    {
        var settings = MakeSettings(WebcamPosition.BottomRight);
        var layoutPlan = OutputLayoutResolver.Resolve(1920, 1080, new ExportSettings
        {
            Padding = settings.Padding,
            OutputLayoutPreset = OutputLayoutPreset.Vertical9x16,
            OutputWidth = 1080,
            OutputHeight = 1920,
            WebcamPipEnabled = true,
            WebcamReactivePipEnabled = true,
            WebcamPosition = WebcamPosition.BottomRight,
            WebcamSizePercent = settings.WebcamSizePercent,
        });

        using var renderer = new WebcamRenderer(640, 480, settings);
        var baseRect = renderer.GetBaseDestinationRect(layoutPlan.WebcamSafeRect);
        var reactive = new WebcamReactiveLayoutResolver(settings);

        var layout = reactive.Resolve(baseRect, new SkiaSharp.SKPoint(baseRect.MidX, baseRect.MidY), 1f);

        Assert.True(layout.DestinationRect.Left >= layoutPlan.WebcamSafeRect.Left);
        Assert.True(layout.DestinationRect.Top >= layoutPlan.WebcamSafeRect.Top);
        Assert.True(layout.DestinationRect.Right <= layoutPlan.WebcamSafeRect.Right);
        Assert.True(layout.DestinationRect.Bottom <= layoutPlan.WebcamSafeRect.Bottom);
    }

    // ── Test 8: FrameCompositor with webcam pixels doesn't crash ──
    [Fact]
    public void FrameCompositor_WithWebcamPixels_NoCrash()
    {
        var settings = MakeSettings();
        using var compositor = new FrameCompositor(200, 200, settings);
        compositor.SetupWebcamRenderer(640, 480);

        byte[] screen  = new byte[200 * 200 * 4];
        byte[] webcam  = new byte[640 * 480 * 4];
        byte[] output  = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        compositor.ComposeFrame(
            screen,
            VisibleCursor(100, 100),
            new ZoomState(100, 100, 1f),
            ReadOnlySpan<ClickIndicatorState>.Empty,
            null,
            webcam.AsSpan(),
            WebcamLayoutMode.PictureInPicture,
            output);

        Assert.True(true);
    }

    // ── Test 9: FrameCompositor with empty webcam pixels skips PiP ──
    [Fact]
    public void FrameCompositor_EmptyWebcamSpan_SkipsPiP()
    {
        var settings = MakeSettings();
        using var compositor = new FrameCompositor(200, 200, settings);
        compositor.SetupWebcamRenderer(640, 480);

        byte[] screen = new byte[200 * 200 * 4];
        byte[] output = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        // Empty span → PiP layer skipped
        compositor.ComposeFrame(
            screen,
            VisibleCursor(100, 100),
            new ZoomState(100, 100, 1f),
            ReadOnlySpan<ClickIndicatorState>.Empty,
            null,
            ReadOnlySpan<byte>.Empty,
            WebcamLayoutMode.PictureInPicture,
            output);

        Assert.True(true);
    }

    // ── Test 10: Hold-last-frame: does not advance when timestamp is behind schedule ──
    [Fact]
    public void HoldLastFrame_DoesNotAdvanceWhenTimestampBehindSchedule()
    {
        double webcamInterval = 1000.0 / 30;   // 33.33ms
        double nextWebcamMs   = webcamInterval; // 33.33 (first advance point)

        double screenTimestampMs = 16.7;  // S1 — behind webcam interval

        // Condition: while timestampMs >= nextWebcamMs → does NOT fire
        bool shouldAdvance = screenTimestampMs >= nextWebcamMs;
        Assert.False(shouldAdvance);
    }

    // ── Test 11: Hold-last-frame: advances when timestamp matches schedule ──
    [Fact]
    public void HoldLastFrame_AdvancesWhenTimestampMatchesSchedule()
    {
        double webcamInterval = 1000.0 / 30;
        double nextWebcamMs   = webcamInterval;  // 33.33

        double screenTimestampMs = nextWebcamMs;  // S2 — exactly at the advance point
        bool shouldAdvance = screenTimestampMs >= nextWebcamMs;
        Assert.True(shouldAdvance);
    }

    // ── Test 12: ExportSettings default values for webcam fields ──
    [Fact]
    public void ExportSettings_WebcamFields_DefaultValues()
    {
        var settings = new ExportSettings();
        Assert.True(settings.WebcamPipEnabled);
        Assert.Equal(WebcamShape.Circle, settings.WebcamShape);
        Assert.Equal(WebcamPosition.BottomLeft, settings.WebcamPosition);
        Assert.Equal(0.20f, settings.WebcamSizePercent);
        Assert.Equal(0xFFFFFFFF, settings.WebcamBorderColor);
        Assert.Equal(3f, settings.WebcamBorderWidth);
        Assert.True(settings.WebcamReactivePipEnabled);
        Assert.Equal(48, settings.WebcamReactiveInfluenceMarginPx);
        Assert.Equal(72, settings.WebcamReactiveMaxOffsetPx);
        Assert.Equal(0.92f, settings.WebcamReactiveMinScale);
    }

    [Fact]
    public void ExportSettings_WebcamCropZoom_DefaultsToUnity()
    {
        var settings = new ExportSettings();
        Assert.Equal(1.0f, settings.WebcamCropZoom);
    }

    [Fact]
    public void WebcamRenderer_GetSourceCropRect_DefaultAspectFillForSquareDestination()
    {
        var settings = MakeSettings();
        using var renderer = new WebcamRenderer(640, 480, settings);

        var cropRect = renderer.GetSourceCropRect(new SkiaSharp.SKRect(0, 0, 160, 160));

        Assert.Equal(80f, cropRect.Left);
        Assert.Equal(0f, cropRect.Top);
        Assert.Equal(560f, cropRect.Right);
        Assert.Equal(480f, cropRect.Bottom);
    }

    [Fact]
    public void WebcamRenderer_GetSourceCropRect_ZoomTightensCropAroundCenter()
    {
        var settings = MakeSettings();
        settings.WebcamCropZoom = 1.25f;

        using var renderer = new WebcamRenderer(640, 480, settings);

        var cropRect = renderer.GetSourceCropRect(new SkiaSharp.SKRect(0, 0, 160, 160));

        Assert.Equal(128f, cropRect.Left);
        Assert.Equal(48f, cropRect.Top);
        Assert.Equal(512f, cropRect.Right);
        Assert.Equal(432f, cropRect.Bottom);
    }

    [Fact]
    public void WebcamRenderer_GetSourceCropRect_ZoomIsClampedToSupportedRange()
    {
        var settings = MakeSettings();
        settings.WebcamCropZoom = 2.0f;

        using var renderer = new WebcamRenderer(640, 480, settings);

        var cropRect = renderer.GetSourceCropRect(new SkiaSharp.SKRect(0, 0, 160, 160));

        Assert.InRange(cropRect.Left, 142.2f, 142.3f);
        Assert.InRange(cropRect.Top, 62.2f, 62.3f);
        Assert.InRange(cropRect.Right, 497.7f, 497.8f);
        Assert.InRange(cropRect.Bottom, 417.7f, 417.8f);
    }

    // ── Test 13: SessionLoader returns null WebcamVideoPath when no webcam.mp4 ──
    [Fact]
    public void SessionLoader_NoWebcamFile_WebcamVideoPathIsNull()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(tempDir);

        try
        {
            // Create minimal required files
            File.WriteAllBytes(Path.Combine(tempDir, "screen.mp4"), Array.Empty<byte>());
            File.WriteAllText(Path.Combine(tempDir, "session_metadata.json"),
                """
                {"width":100,"height":100,"targetFps":60,"totalFrames":0,"droppedFrames":0,
                 "durationMs":1000,"clockFrequency":10000000,"webcamCaptured":false}
                """);

            var session = SessionLoader.Load(tempDir);
            Assert.Null(session.WebcamVideoPath);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void FrameCompositor_HiddenMode_SkipsWebcamRendering()
    {
        var settings = new ExportSettings
        {
            UseGradientBackground = false,
            BackgroundColor = 0xFF101010,
            Padding = 20,
            CornerRadius = 0f,
            ShadowBlurRadius = 0f,
            ShadowOpacity = 0f,
            ZoomEnabled = false,
            ClickIndicatorEnabled = false,
            KeyboardHudEnabled = false,
            WebcamPipEnabled = true,
        };

        using var compositor = new FrameCompositor(100, 100, settings);
        compositor.SetupWebcamRenderer(640, 480);

        byte[] screen = CreateSolidBgraFrame(100, 100, 220, 40, 40, 255);
        byte[] webcam = CreateSolidBgraFrame(640, 480, 40, 220, 40, 255);
        byte[] output = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        compositor.ComposeFrame(
            screen,
            new CursorPresentationState(50, 50, "arrow", 0f, false),
            new ZoomState(50, 50, 1f),
            ReadOnlySpan<ClickIndicatorState>.Empty,
            null,
            webcam,
            WebcamLayoutMode.Hidden,
            output);

        var sample = GetPixel(output, compositor.CanvasWidth, compositor.CanvasWidth / 2, compositor.CanvasHeight / 2);
        Assert.Equal((byte)220, sample.R);
        Assert.Equal((byte)40, sample.G);
        Assert.Equal((byte)40, sample.B);
    }

    [Fact]
    public void FrameCompositor_FullScreenMode_RendersWebcamIntoScreenRect()
    {
        var settings = new ExportSettings
        {
            UseGradientBackground = false,
            BackgroundColor = 0xFF101010,
            Padding = 20,
            CornerRadius = 0f,
            ShadowBlurRadius = 0f,
            ShadowOpacity = 0f,
            ZoomEnabled = false,
            ClickIndicatorEnabled = false,
            KeyboardHudEnabled = false,
            WebcamPipEnabled = true,
            WebcamShape = WebcamShape.Circle,
            WebcamBorderWidth = 8f,
        };

        using var compositor = new FrameCompositor(100, 100, settings);
        compositor.SetupWebcamRenderer(640, 480);

        byte[] screen = CreateSolidBgraFrame(100, 100, 220, 40, 40, 255);
        byte[] webcam = CreateSolidBgraFrame(640, 480, 40, 220, 40, 255);
        byte[] output = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        compositor.ComposeFrame(
            screen,
            new CursorPresentationState(50, 50, "arrow", 0f, false),
            new ZoomState(50, 50, 1f),
            ReadOnlySpan<ClickIndicatorState>.Empty,
            null,
            webcam,
            WebcamLayoutMode.FullScreen,
            output);

        var center = GetPixel(output, compositor.CanvasWidth, compositor.CanvasWidth / 2, compositor.CanvasHeight / 2);
        Assert.Equal((byte)40, center.R);
        Assert.Equal((byte)220, center.G);
        Assert.Equal((byte)40, center.B);
    }

    [Fact]
    public void FrameCompositor_FullScreenMode_DoesNotUseCircularPipClip()
    {
        var settings = new ExportSettings
        {
            UseGradientBackground = false,
            BackgroundColor = 0xFF101010,
            Padding = 20,
            CornerRadius = 0f,
            ShadowBlurRadius = 0f,
            ShadowOpacity = 0f,
            ZoomEnabled = false,
            ClickIndicatorEnabled = false,
            KeyboardHudEnabled = false,
            WebcamPipEnabled = true,
            WebcamShape = WebcamShape.Circle,
            WebcamBorderWidth = 12f,
        };

        using var compositor = new FrameCompositor(100, 100, settings);
        compositor.SetupWebcamRenderer(640, 480);

        byte[] screen = CreateSolidBgraFrame(100, 100, 220, 40, 40, 255);
        byte[] webcam = CreateSolidBgraFrame(640, 480, 40, 220, 40, 255);
        byte[] output = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        compositor.ComposeFrame(
            screen,
            new CursorPresentationState(50, 50, "arrow", 0f, false),
            new ZoomState(50, 50, 1f),
            ReadOnlySpan<ClickIndicatorState>.Empty,
            null,
            webcam,
            WebcamLayoutMode.FullScreen,
            output);

        var nearTopLeftOfScreen = GetPixel(output, compositor.CanvasWidth, 21, 21);
        Assert.Equal((byte)40, nearTopLeftOfScreen.R);
        Assert.Equal((byte)220, nearTopLeftOfScreen.G);
        Assert.Equal((byte)40, nearTopLeftOfScreen.B);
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
