using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using ScreenStudio.Core.Clock;
using ScreenStudio.Core.Interop;

namespace ScreenStudio.Core.Cursor;

/// <summary>
/// Polls cursor position and type at ~60Hz using GetCursorPos + GetCursorInfo.
/// Runs on a dedicated background Task. Thread-safe — all state accessed via
/// ConcurrentBag and CancellationToken.
/// </summary>
public sealed class CursorTracker : IDisposable
{
    private readonly HighResolutionClock _clock;
    private readonly ConcurrentBag<CursorSample> _samples = new();
    private CancellationTokenSource? _cts;

    public IReadOnlyCollection<CursorSample> Samples => _samples;

    public CursorTracker(HighResolutionClock clock) => _clock = clock;

    public void Start()
    {
        _cts = new CancellationTokenSource();
        Task.Run(() => PollLoop(_cts.Token), _cts.Token);
    }

    private async Task PollLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            // Read cursor position
            NativeMethods.GetCursorPos(out var pt);

            // Read cursor info (type)
            var ci = new NativeMethods.CURSORINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.CURSORINFO>()
            };
            NativeMethods.GetCursorInfo(ref ci);

            _samples.Add(new CursorSample(
                X:              pt.X,
                Y:              pt.Y,
                CursorType:     ResolveCursorType(ci.hCursor),
                TimestampTicks: _clock.ElapsedTicks));

            try
            {
                await Task.Delay(16, ct);   // ~60fps polling
            }
            catch (TaskCanceledException)
            {
                break;
            }
        }
    }

    private static string ResolveCursorType(IntPtr hCursor)
    {
        // Compare against well-known system cursor handle values
        IntPtr arrow = NativeMethods.LoadCursor(IntPtr.Zero, 32512);    // IDC_ARROW
        IntPtr ibeam = NativeMethods.LoadCursor(IntPtr.Zero, 32513);    // IDC_IBEAM
        IntPtr hand  = NativeMethods.LoadCursor(IntPtr.Zero, 32649);    // IDC_HAND
        IntPtr wait  = NativeMethods.LoadCursor(IntPtr.Zero, 32514);    // IDC_WAIT
        IntPtr cross = NativeMethods.LoadCursor(IntPtr.Zero, 32515);    // IDC_CROSS
        IntPtr sizeNS = NativeMethods.LoadCursor(IntPtr.Zero, 32645);   // IDC_SIZENS
        IntPtr sizeWE = NativeMethods.LoadCursor(IntPtr.Zero, 32644);   // IDC_SIZEWE

        if (hCursor == arrow)  return "arrow";
        if (hCursor == ibeam)  return "ibeam";
        if (hCursor == hand)   return "hand";
        if (hCursor == wait)   return "wait";
        if (hCursor == cross)  return "cross";
        if (hCursor == sizeNS) return "size-ns";
        if (hCursor == sizeWE) return "size-we";
        return "unknown";
    }

    public void Stop() => _cts?.Cancel();

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
    }
}
