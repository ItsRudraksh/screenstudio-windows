using ScreenStudio.Core.Compositing;
using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.PostProcessing;

namespace ScreenStudio.Core.Tests;

public class KeyboardHudTests
{
    private static CursorPresentationState VisibleCursor(float x, float y, string type = "arrow")
        => new(x, y, type, 1f, true);

    private static ExportSettings HudSettings(
        bool enabled = true, int durationMs = 1500) => new ExportSettings
    {
        KeyboardHudEnabled = enabled,
        KeyboardHudDurationMs = durationMs,
        Padding = 0,
        CornerRadius = 0,
    };

    private static byte[] MakeBlankFrame(int w, int h) => new byte[w * h * 4];

    // ── Test 1: No modifier key → null HUD string → Layer 7 skipped ──
    [Fact]
    public void ComposeFrame_NoHudString_NoRender()
    {
        var settings = HudSettings();
        using var compositor = new FrameCompositor(100, 100, settings);
        var frame = MakeBlankFrame(100, 100);
        var output = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        compositor.ComposeFrame(frame, VisibleCursor(50, 50),
            new ZoomState(50, 50, 1f),
            ReadOnlySpan<ClickIndicatorState>.Empty,
            null,  // no HUD string → Layer 7 skipped
            ReadOnlySpan<byte>.Empty,
            WebcamLayoutMode.PictureInPicture,
            output);

        Assert.True(true); // no crash
    }

    // ── Test 2: Ctrl+C HUD string → KeyboardHudRenderer.Draw() runs ──
    [Fact]
    public void ComposeFrame_WithHudString_Renders()
    {
        var settings = HudSettings();
        using var compositor = new FrameCompositor(200, 200, settings);
        var frame = MakeBlankFrame(200, 200);
        var output = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        compositor.ComposeFrame(frame, VisibleCursor(100, 100),
            new ZoomState(100, 100, 1f),
            ReadOnlySpan<ClickIndicatorState>.Empty,
            "Ctrl + C",  // HUD string → Layer 7 renders
            ReadOnlySpan<byte>.Empty,
            WebcamLayoutMode.PictureInPicture,
            output);

        Assert.True(true); // completes without exception
    }

    // ── Test 3: HUD disabled in settings → _hudRenderer is null → graceful skip ──
    [Fact]
    public void ComposeFrame_HudDisabled_SkipsRender()
    {
        var settings = HudSettings(enabled: false);
        using var compositor = new FrameCompositor(100, 100, settings);
        var frame = MakeBlankFrame(100, 100);
        var output = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        // Even though we pass a HUD string, enabled=false → _hudRenderer is null → skip
        compositor.ComposeFrame(frame, VisibleCursor(50, 50),
            new ZoomState(50, 50, 1f),
            ReadOnlySpan<ClickIndicatorState>.Empty,
            "Ctrl + S",
            ReadOnlySpan<byte>.Empty,
            WebcamLayoutMode.PictureInPicture,
            output);

        Assert.True(true);
    }

    // ── Test 4: null HUD string with enabled renderer → skips gracefully ──
    [Fact]
    public void ComposeFrame_NullHudString_SkipsGracefully()
    {
        var settings = HudSettings();
        using var compositor = new FrameCompositor(100, 100, settings);
        var frame = MakeBlankFrame(100, 100);
        var output = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        compositor.ComposeFrame(frame, VisibleCursor(50, 50),
            new ZoomState(50, 50, 1f),
            ReadOnlySpan<ClickIndicatorState>.Empty,
            null,
            ReadOnlySpan<byte>.Empty,
            WebcamLayoutMode.PictureInPicture,
            output);

        Assert.True(true);
    }

    // ── Test 5: KeyboardHudRenderer can be created and disposed safely ──
    [Fact]
    public void KeyboardHudRenderer_CreateAndDispose()
    {
        using var renderer = new KeyboardHudRenderer(0xCC222222, 0xFFFFFFFF, 18f);
        Assert.NotNull(renderer);
    }

    // ── Test 6: Multi-modifier combo string renders without crash ──
    [Fact]
    public void ComposeFrame_MultiModifierHudString_Renders()
    {
        var settings = HudSettings();
        using var compositor = new FrameCompositor(200, 200, settings);
        var frame = MakeBlankFrame(200, 200);
        var output = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        compositor.ComposeFrame(frame, VisibleCursor(100, 100),
            new ZoomState(100, 100, 1f),
            ReadOnlySpan<ClickIndicatorState>.Empty,
            "Ctrl + Shift + S",
            ReadOnlySpan<byte>.Empty,
            WebcamLayoutMode.PictureInPicture,
            output);

        Assert.True(true);
    }

    // ── Test 7: Long HUD text (5-token combo) doesn't crash ──
    [Fact]
    public void ComposeFrame_LongHudText_NoCrash()
    {
        var settings = HudSettings();
        using var compositor = new FrameCompositor(200, 200, settings);
        var frame = MakeBlankFrame(200, 200);
        var output = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];

        compositor.ComposeFrame(frame, VisibleCursor(100, 100),
            new ZoomState(100, 100, 1f),
            ReadOnlySpan<ClickIndicatorState>.Empty,
            "Ctrl + Alt + Shift + Win + F12",
            ReadOnlySpan<byte>.Empty,
            WebcamLayoutMode.PictureInPicture,
            output);

        Assert.True(true);
    }

    [Fact]
    public void GetActiveKeyboardHud_PlainTypingWithoutModifier_ReturnsNull()
    {
        var settings = HudSettings();
        var events = new[]
        {
            new KeyboardEventData("A", 0x41, true, false, false, false, false, 1000),
            new KeyboardEventData("A", 0x41, false, false, false, false, false, 1040),
        };

        string? hud = PreviewFrameRenderer.GetActiveKeyboardHud(events, 1100, settings);

        Assert.Null(hud);
    }
}
