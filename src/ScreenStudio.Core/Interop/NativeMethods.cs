using System.Runtime.InteropServices;

namespace ScreenStudio.Core.Interop;

/// <summary>
/// All Win32 P/Invoke declarations used across the Core library.
/// </summary>
internal static class NativeMethods
{
    // ── Cursor / input ─────────────────────────────────────────────────────────

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetCursorInfo(ref CURSORINFO pci);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr LoadCursor(IntPtr hInstance, int lpCursorName);

    // ── DPI helpers ────────────────────────────────────────────────────────────
    //
    // These are the Fix-2B fallback.  The manifest's PerMonitorV2 declaration
    // (Fix 2A) should make GetCursorPos / WH_MOUSE_LL return physical-pixel
    // coordinates automatically.  If a coordinate offset still exists after the
    // manifest fix, call GetDpiForSystem() (or GetDpiForWindow for per-monitor)
    // and multiply the returned logical coordinate by (dpi / 96.0f).
    //
    // Do NOT apply this scaling if Fix 2A works — doing so would double-scale.

    /// <summary>
    /// Returns the system-wide DPI value (dots per inch).
    /// 96 = 100 % scaling, 120 = 125 %, 144 = 150 %.
    /// Available on Windows 10 build 1607+.
    /// </summary>
    [DllImport("user32.dll")]
    internal static extern int GetDpiForSystem();

    /// <summary>
    /// Returns the per-monitor DPI for the window identified by <paramref name="hwnd"/>.
    /// Returns 0 if the window handle is invalid.
    /// Available on Windows 10 build 1607+.
    /// </summary>
    [DllImport("user32.dll")]
    internal static extern uint GetDpiForWindow(IntPtr hwnd);

    // ── Mouse hook ─────────────────────────────────────────────────────────────

    internal delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr SetWindowsHookEx(
        int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    // ── Keyboard hook ──────────────────────────────────────────────────────────

    internal delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr SetWindowsHookEx(
        int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    internal static extern short GetKeyState(int nVirtKey);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    internal static extern int GetKeyNameText(int lParam, char[] lpString, int cchSize);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    internal static extern IntPtr CallNextHookEx(
        IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    // ── Message pump ───────────────────────────────────────────────────────────

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern int GetMessage(
        out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    internal static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    internal static extern IntPtr DispatchMessage(ref MSG lpmsg);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool PostThreadMessage(
        uint idThread, uint Msg, IntPtr wParam, IntPtr lParam);

    // ── Thread ID ──────────────────────────────────────────────────────────────

    [DllImport("kernel32.dll")]
    internal static extern uint GetCurrentThreadId();

    // ── Module handle (for hook registration) ─────────────────────────────────

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    internal static extern IntPtr GetModuleHandle(string? lpModuleName);

    // ── Structs ────────────────────────────────────────────────────────────────

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CURSORINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }
}
