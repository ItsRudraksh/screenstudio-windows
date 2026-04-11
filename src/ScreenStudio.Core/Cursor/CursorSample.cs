namespace ScreenStudio.Core.Cursor;

/// <summary>
/// A single cursor position/type sample captured at ~60Hz.
/// TimestampTicks is in HighResolutionClock (Stopwatch) ticks.
/// </summary>
public readonly record struct CursorSample(
    int X,
    int Y,
    string CursorType,
    long TimestampTicks);
