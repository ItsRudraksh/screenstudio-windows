using SkiaSharp;

namespace ScreenStudio.Core.Compositing;

public readonly record struct WebcamReactiveLayoutState(
    SKRect DestinationRect,
    float Scale,
    float RetreatFactor);
