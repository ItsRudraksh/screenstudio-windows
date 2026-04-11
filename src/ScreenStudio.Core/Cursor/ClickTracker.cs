using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ScreenStudio.Core.Clock;
using ScreenStudio.Core.Interop;

namespace ScreenStudio.Core.Cursor;

/// <summary>
/// Captures mouse button events (click/release) using a WH_MOUSE_LL low-level hook.
/// Runs a dedicated thread that owns the hook and pumps Win32 messages so the hook
/// callback fires correctly.
///
/// IMPORTANT: Stop() uses the OS thread ID (captured via GetCurrentThreadId() inside
/// HookThreadProc, not ManagedThreadId which is a CLR concept) to post WM_QUIT.
/// </summary>
public sealed class ClickTracker : IDisposable
{
    private readonly HighResolutionClock _clock;
    private readonly ConcurrentBag<ClickEvent> _events = new();

    private IntPtr _hookHandle;
    private NativeMethods.LowLevelMouseProc? _hookProc;    // keep alive to prevent GC
    private Thread? _hookThread;
    private uint _osThreadId;   // Win32 thread ID — captured inside HookThreadProc

    public IReadOnlyCollection<ClickEvent> Events => _events;

    public ClickTracker(HighResolutionClock clock) => _clock = clock;

    public void Start()
    {
        _hookThread = new Thread(HookThreadProc)
        {
            IsBackground = true,
            Name = "MouseHookThread"
        };
        _hookThread.Start();
    }

    private void HookThreadProc()
    {
        // Capture the OS (Win32) thread ID while we are on this thread.
        // PostThreadMessage requires the Win32 ID, NOT the CLR ManagedThreadId.
        _osThreadId = NativeMethods.GetCurrentThreadId();

        // Install the low-level mouse hook on this thread
        _hookProc = HookCallback;
        using var module = Process.GetCurrentProcess().MainModule!;
        _hookHandle = NativeMethods.SetWindowsHookEx(
            14,     // WH_MOUSE_LL
            _hookProc,
            NativeMethods.GetModuleHandle(module.ModuleName),
            0);     // 0 = global hook (all threads)

        if (_hookHandle == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            Debug.WriteLine($"[ClickTracker] SetWindowsHookEx failed: {err}");
            return;
        }

        // Run a Win32 message loop — hook callbacks are dispatched here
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
            var mouseData = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
            int msg       = wParam.ToInt32();

            MouseButton? button = null;
            bool? isDown = null;

            switch (msg)
            {
                case 0x0201: button = MouseButton.Left;   isDown = true;  break; // WM_LBUTTONDOWN
                case 0x0202: button = MouseButton.Left;   isDown = false; break; // WM_LBUTTONUP
                case 0x0204: button = MouseButton.Right;  isDown = true;  break; // WM_RBUTTONDOWN
                case 0x0205: button = MouseButton.Right;  isDown = false; break; // WM_RBUTTONUP
                case 0x0207: button = MouseButton.Middle; isDown = true;  break; // WM_MBUTTONDOWN
                case 0x0208: button = MouseButton.Middle; isDown = false; break; // WM_MBUTTONUP
            }

            if (button.HasValue && isDown.HasValue)
            {
                _events.Add(new ClickEvent(
                    X:              mouseData.pt.X,
                    Y:              mouseData.pt.Y,
                    Button:         button.Value,
                    IsDown:         isDown.Value,
                    TimestampTicks: _clock.ElapsedTicks));
            }
        }

        return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    public void Stop()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }

        // Post WM_QUIT to the hook thread to break its GetMessage() loop.
        // Must use the Win32 OS thread ID stored in _osThreadId, not ManagedThreadId.
        if (_osThreadId != 0)
        {
            NativeMethods.PostThreadMessage(_osThreadId, 0x0012, IntPtr.Zero, IntPtr.Zero); // WM_QUIT
        }
    }

    public void Dispose() => Stop();
}
