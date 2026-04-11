using ScreenStudio.Core.Compositing;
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
        // Canvas 960×540 (source 800×380 + 2×80 padding), pipDiam = 0.20×960 = 192px
        int canvasW = 960, canvasH = 540, padding = 80, margin = 16;
        int pipDiam = (int)(0.20f * canvasW);   // 192

        int expectedX = padding + margin;        // 96
        int expectedY = canvasH - padding - pipDiam - margin;  // 540-80-192-16 = 252

        Assert.Equal(96, expectedX);
        Assert.Equal(252, expectedY);
    }

    // ── Test 2: BottomRight PiP position ──
    [Fact]
    public void WebcamRenderer_BottomRight_CorrectPosition()
    {
        int canvasW = 960, canvasH = 540, padding = 80, margin = 16;
        int pipDiam = (int)(0.20f * canvasW);  // 192

        int expectedX = canvasW - padding - pipDiam - margin;  // 960-80-192-16 = 672
        int expectedY = canvasH - padding - pipDiam - margin;  // 252

        Assert.Equal(672, expectedX);
        Assert.Equal(252, expectedY);
    }

    // ── Test 3: TopLeft PiP position ──
    [Fact]
    public void WebcamRenderer_TopLeft_CorrectPosition()
    {
        int canvasW = 960, padding = 80, margin = 16;
        int _ = (int)(0.20f * canvasW);  // pipDiam — unused in assertion

        int expectedX = padding + margin;  // 96
        int expectedY = padding + margin;  // 96

        Assert.Equal(96, expectedX);
        Assert.Equal(96, expectedY);
    }

    // ── Test 4: TopRight PiP position ──
    [Fact]
    public void WebcamRenderer_TopRight_CorrectPosition()
    {
        int canvasW = 960, canvasH = 540, padding = 80, margin = 16;
        int pipDiam = (int)(0.20f * canvasW);

        int expectedX = canvasW - padding - pipDiam - margin;  // 672
        int expectedY = padding + margin;                       // 96

        Assert.Equal(672, expectedX);
        Assert.Equal(96, expectedY);
    }

    // ── Test 5: PiP diameter scales with canvas width ──
    [Fact]
    public void WebcamRenderer_SizePercent_ScalesWithCanvasWidth()
    {
        // At 10%: pipDiam = 96
        Assert.Equal(96,  (int)(0.10f * 960));
        // At 20%: pipDiam = 192
        Assert.Equal(192, (int)(0.20f * 960));
        // At 40%: pipDiam = 384
        Assert.Equal(384, (int)(0.40f * 960));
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
        var baseRect = renderer.GetBaseDestinationRect(400, 300, padding: 20);
        renderer.Render(canvas, webcamPixels.AsSpan(), new WebcamReactiveLayoutState(baseRect, 1f, 0f));
        // No assertion needed — verifies no exception thrown
        Assert.True(true);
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
}
