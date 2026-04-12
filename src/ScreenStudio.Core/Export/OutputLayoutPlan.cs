using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Export;

public readonly record struct OutputRectF(float Left, float Top, float Right, float Bottom)
{
    public float Width => Right - Left;
    public float Height => Bottom - Top;
    public float MidX => Left + (Width * 0.5f);
    public float MidY => Top + (Height * 0.5f);
}

public sealed record OutputLayoutPlan(
    OutputLayoutPreset LayoutPreset,
    int CanvasWidth,
    int CanvasHeight,
    OutputRectF ScreenRect,
    OutputRectF WebcamSafeRect,
    OutputRectF KeyboardHudSafeRect,
    float ScreenScale,
    int SourceWidth,
    int SourceHeight,
    OutputRectF SourceViewportRect,
    OutputRectF SourceViewportNormalizedRect);
