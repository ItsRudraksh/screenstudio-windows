namespace ScreenStudio.Core.Cursor;

/// <summary>
/// A single keyboard press or release captured via WH_KEYBOARD_LL hook.
/// TimestampTicks is in HighResolutionClock (Stopwatch) ticks.
/// Full key telemetry is recorded; downstream consumers decide whether to use all keys or shortcut-only subsets.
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
