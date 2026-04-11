namespace ScreenStudio.Core.Cursor;

/// <summary>
/// Mouse button identifier for click events.
/// </summary>
public enum MouseButton { Left, Right, Middle }

/// <summary>
/// A single mouse button press or release captured via WH_MOUSE_LL hook.
/// TimestampTicks is in HighResolutionClock (Stopwatch) ticks.
/// </summary>
public readonly record struct ClickEvent(
    int X,
    int Y,
    MouseButton Button,
    bool IsDown,
    long TimestampTicks);
