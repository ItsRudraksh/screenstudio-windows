using System.Runtime.InteropServices;
using Windows.Graphics.Capture;

namespace ScreenStudio.App;

internal readonly record struct DisplayMonitorSnapshot(
    string FriendlyName,
    string DeviceName,
    int Left,
    int Top,
    int Width,
    int Height,
    int ScalePercent,
    bool IsPrimary)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
}

internal readonly record struct Int32Rect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
}

internal static class DisplayMonitorCatalog
{
    public static IReadOnlyList<DisplayMonitorSnapshot> Enumerate()
    {
        var snapshots = new List<DisplayMonitorSnapshot>();
        EnumDisplayMonitors(nint.Zero, nint.Zero, (monitor, _, _, _) =>
        {
            if (TryCreateSnapshot(monitor, out DisplayMonitorSnapshot snapshot))
                snapshots.Add(snapshot);

            return true;
        }, nint.Zero);

        return snapshots;
    }

    public static Int32Rect GetVirtualBounds(IReadOnlyList<DisplayMonitorSnapshot> displays)
    {
        if (displays.Count == 0)
            return new Int32Rect(0, 0, 1920, 1080);

        int left = displays.Min(display => display.Left);
        int top = displays.Min(display => display.Top);
        int right = displays.Max(display => display.Right);
        int bottom = displays.Max(display => display.Bottom);
        return new Int32Rect(left, top, right - left, bottom - top);
    }

    public static bool TryResolveForCaptureItem(GraphicsCaptureItem item, out DisplayMonitorSnapshot snapshot)
    {
        IReadOnlyList<DisplayMonitorSnapshot> displays = Enumerate();
        return TryResolveForCaptureItem(displays, item.DisplayName, item.Size.Width, item.Size.Height, out snapshot);
    }

    internal static bool TryResolveForCaptureItem(
        IReadOnlyList<DisplayMonitorSnapshot> displays,
        string? displayName,
        int width,
        int height,
        out DisplayMonitorSnapshot snapshot)
    {
        if (displays.Count == 0)
        {
            snapshot = default;
            return false;
        }

        List<DisplayMonitorSnapshot> exactSizeMatches = displays
            .Where(display => display.Width == width && display.Height == height)
            .ToList();

        if (TryGetSingleDisplay(
            displays,
            display => string.Equals(display.FriendlyName, displayName, StringComparison.OrdinalIgnoreCase)
                && display.Width == width
                && display.Height == height,
            out snapshot))
        {
            return true;
        }

        if (TryGetSingleDisplay(
            displays,
            display => string.Equals(display.DeviceName, displayName, StringComparison.OrdinalIgnoreCase)
                && display.Width == width
                && display.Height == height,
            out snapshot))
        {
            return true;
        }

        if (TryGetSingleDisplay(
            displays,
            display => string.Equals(display.FriendlyName, displayName, StringComparison.OrdinalIgnoreCase),
            out snapshot))
        {
            return true;
        }

        if (TryGetSingleDisplay(
            displays,
            display => string.Equals(display.DeviceName, displayName, StringComparison.OrdinalIgnoreCase),
            out snapshot))
        {
            return true;
        }

        if (exactSizeMatches.Count == 1)
        {
            snapshot = exactSizeMatches[0];
            return true;
        }

        List<DisplayMonitorSnapshot> primarySizeMatches = exactSizeMatches
            .Where(display => display.IsPrimary)
            .ToList();
        if (primarySizeMatches.Count == 1)
        {
            snapshot = primarySizeMatches[0];
            return true;
        }

        snapshot = default;
        return false;
    }

    private static bool TryGetSingleDisplay(
        IReadOnlyList<DisplayMonitorSnapshot> displays,
        Func<DisplayMonitorSnapshot, bool> predicate,
        out DisplayMonitorSnapshot snapshot)
    {
        List<DisplayMonitorSnapshot> matches = displays.Where(predicate).ToList();
        if (matches.Count == 1)
        {
            snapshot = matches[0];
            return true;
        }

        snapshot = default;
        return false;
    }

    private static bool TryCreateSnapshot(nint monitor, out DisplayMonitorSnapshot snapshot)
    {
        snapshot = default;

        MONITORINFOEX monitorInfo = new() { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (!GetMonitorInfo(monitor, ref monitorInfo))
            return false;

        DISPLAY_DEVICE displayDevice = new() { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
        string friendlyName = monitorInfo.szDevice;
        if (EnumDisplayDevices(monitorInfo.szDevice, 0, ref displayDevice, 0) && !string.IsNullOrWhiteSpace(displayDevice.DeviceString))
            friendlyName = displayDevice.DeviceString;

        int scalePercent = 100;
        if (GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 && dpiX > 0)
            scalePercent = (int)Math.Round((dpiX / 96d) * 100d);

        snapshot = new DisplayMonitorSnapshot(
            FriendlyName: friendlyName.Trim(),
            DeviceName: monitorInfo.szDevice.TrimEnd('\0'),
            Left: monitorInfo.rcMonitor.left,
            Top: monitorInfo.rcMonitor.top,
            Width: monitorInfo.rcMonitor.right - monitorInfo.rcMonitor.left,
            Height: monitorInfo.rcMonitor.bottom - monitorInfo.rcMonitor.top,
            ScalePercent: scalePercent,
            IsPrimary: (monitorInfo.dwFlags & 0x1) != 0);
        return true;
    }

    private const uint MDT_EFFECTIVE_DPI = 0;

    private delegate bool MonitorEnumProc(nint monitor, nint hdc, nint rect, nint lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(nint hdc, nint lprcClip, MonitorEnumProc callback, nint dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint hMonitor, ref MONITORINFOEX lpmi);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint hmonitor, uint dpiType, out uint dpiX, out uint dpiY);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }
}
