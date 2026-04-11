namespace ScreenStudio.Core.Cursor;

/// <summary>
/// A single keyboard press or release captured via WH_KEYBOARD_LL hook.
/// TimestampTicks is in HighResolutionClock (Stopwatch) ticks.
/// Only events with at least one modifier active (or events where the key IS a modifier) are recorded.
/// </summary>
public readonly record struct KeyboardEvent(
    string KeyLabel,
    int VkCode,
    bool IsDown,
    bool Ctrl,
    bool Shift,
    bool Alt,
    bool Win,
    long TimestampTicks);
