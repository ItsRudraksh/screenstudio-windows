namespace ScreenStudio.Core.PostProcessing;

public readonly record struct CursorPresentationState(
    float SourceX,
    float SourceY,
    string CursorType,
    float Opacity,
    bool IsVisible);
