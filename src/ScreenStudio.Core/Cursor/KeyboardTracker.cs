using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ScreenStudio.Core.Clock;
using ScreenStudio.Core.Interop;

namespace ScreenStudio.Core.Cursor;

/// <summary>
/// Captures keyboard shortcut events using a WH_KEYBOARD_LL low-level hook.
/// Only records events where at least one modifier (Ctrl/Shift/Alt/Win) is active,
/// or where the key itself is a modifier (to capture modifier-only combos).
/// Mirrors ClickTracker: dedicated thread, own message pump, independently stoppable.
/// </summary>
public sealed class KeyboardTracker : IDisposable
{
    private readonly HighResolutionClock _clock;
    private readonly ConcurrentBag<KeyboardEvent> _events = new();

    private IntPtr _hookHandle;
    private NativeMethods.LowLevelKeyboardProc? _hookProc;  // prevent GC collection
    private Thread? _hookThread;
    private uint _osThreadId;

    public IReadOnlyCollection<KeyboardEvent> Events => _events;

    public KeyboardTracker(HighResolutionClock clock) => _clock = clock;

    public void Start()
    {
        _hookThread = new Thread(HookThreadProc)
        {
            IsBackground = true,
            Name = "KeyboardHookThread"
        };
        _hookThread.Start();
    }

    private void HookThreadProc()
    {
        _osThreadId = NativeMethods.GetCurrentThreadId();

        _hookProc = HookCallback;
        using var module = Process.GetCurrentProcess().MainModule!;
        _hookHandle = NativeMethods.SetWindowsHookEx(
            13,     // WH_KEYBOARD_LL
            _hookProc,
            NativeMethods.GetModuleHandle(module.ModuleName),
            0);

        if (_hookHandle == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            Debug.WriteLine($"[KeyboardTracker] SetWindowsHookEx failed: {err}");
            return;
        }

        NativeMethods.MSG msg;
        while (NativeMethods.GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
        {
            NativeMethods.TranslateMessage(ref msg);
            NativeMethods.DispatchMessage(ref msg);
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();

            bool isKeyDown = msg == 0x0100 || msg == 0x0104;  // WM_KEYDOWN || WM_SYSKEYDOWN
            bool isKeyUp   = msg == 0x0101 || msg == 0x0105;  // WM_KEYUP   || WM_SYSKEYUP

            if (isKeyDown || isKeyUp)
            {
                var kbData = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                int vk = (int)kbData.vkCode;

                // Sample modifier state synchronized with the current message
                bool ctrl  = (NativeMethods.GetKeyState(0x11) & 0x8000) != 0;
                bool shift = (NativeMethods.GetKeyState(0x10) & 0x8000) != 0;
                bool alt   = (NativeMethods.GetKeyState(0x12) & 0x8000) != 0;
                bool win   = (NativeMethods.GetKeyState(0x5B) & 0x8000) != 0
                          || (NativeMethods.GetKeyState(0x5C) & 0x8000) != 0;

                bool isModifierKey = vk is 0x10 or 0x11 or 0x12
                                  or 0x5B or 0x5C               // VK_SHIFT, VK_CONTROL, VK_MENU, VK_LWIN, VK_RWIN
                                  or 0xA0 or 0xA1               // VK_LSHIFT, VK_RSHIFT
                                  or 0xA2 or 0xA3               // VK_LCONTROL, VK_RCONTROL
                                  or 0xA4 or 0xA5;              // VK_LMENU, VK_RMENU

                bool hasModifier = ctrl || shift || alt || win;

                // Only record if at least one modifier is active OR the key IS a modifier
                if (hasModifier || isModifierKey)
                {
                    string label = ResolveKeyLabel(vk, kbData.scanCode, kbData.flags);

                    _events.Add(new KeyboardEvent(
                        KeyLabel:       label,
                        VkCode:         vk,
                        IsDown:         isKeyDown,
                        Ctrl:           ctrl,
                        Shift:          shift,
                        Alt:            alt,
                        Win:            win,
                        TimestampTicks: _clock.ElapsedTicks));
                }
            }
        }

        return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    // ── Key label resolution ─────────────────────────────────────────────────

    private static readonly Dictionary<int, string> SpecialKeys = new()
    {
        [0x08] = "Backspace",  [0x09] = "Tab",      [0x0D] = "Enter",     [0x1B] = "Esc",
        [0x20] = "Space",      [0x2E] = "Del",       [0x2D] = "Ins",
        [0x24] = "Home",       [0x23] = "End",       [0x21] = "PgUp",     [0x22] = "PgDn",
        [0x25] = "←",          [0x26] = "↑",         [0x27] = "→",        [0x28] = "↓",
        [0x2C] = "PrtSc",      [0x91] = "ScrLk",     [0x13] = "Pause",
        // F1–F12
        [0x70] = "F1",  [0x71] = "F2",  [0x72] = "F3",  [0x73] = "F4",
        [0x74] = "F5",  [0x75] = "F6",  [0x76] = "F7",  [0x77] = "F8",
        [0x78] = "F9",  [0x79] = "F10", [0x7A] = "F11", [0x7B] = "F12",
        // Modifiers (when the key itself is the event)
        [0x10] = "Shift",  [0xA0] = "Shift",  [0xA1] = "Shift",
        [0x11] = "Ctrl",   [0xA2] = "Ctrl",   [0xA3] = "Ctrl",
        [0x12] = "Alt",    [0xA4] = "Alt",    [0xA5] = "Alt",
        [0x5B] = "Win",    [0x5C] = "Win",
    };

    private static string ResolveKeyLabel(int vkCode, uint scanCode, uint flags)
    {
        if (SpecialKeys.TryGetValue(vkCode, out string? special))
            return special;

        // Use GetKeyNameText for printable keys
        // lParam for GetKeyNameText: bits 16–23 = scan code, bit 24 = extended flag
        uint extended = (flags & 0x01) != 0 ? 1u : 0u;  // LLKHF_EXTENDED
        int lParam = (int)((scanCode << 16) | (extended << 24));

        var buffer = new char[64];
        int len = NativeMethods.GetKeyNameText(lParam, buffer, buffer.Length);
        if (len > 0)
            return new string(buffer, 0, len);

        return $"0x{vkCode:X2}";
    }

    public void Stop()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }

        if (_osThreadId != 0)
        {
            NativeMethods.PostThreadMessage(_osThreadId, 0x0012, IntPtr.Zero, IntPtr.Zero);  // WM_QUIT
        }
    }

    public void Dispose() => Stop();
}
