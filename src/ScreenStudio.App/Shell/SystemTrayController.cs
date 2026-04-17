using System.Drawing;
using System.Runtime.InteropServices;
using ScreenStudio.App.Interop;

namespace ScreenStudio.App.Shell;

internal sealed class SystemTrayController : IDisposable
{
    private const uint TrayIconId = 1;
    private const int MaxToolTipLength = 63;
    private const uint TrayCallbackMessage = HotkeyNativeMethods.WM_APP + 0x42;
    private const int ShowCommandId = 1001;
    private const int PrimaryActionCommandId = 1002;
    private const int StopCommandId = 1003;
    private const int ExitCommandId = 1004;

    private readonly nint _windowHandle;
    private readonly Icon _icon;
    private readonly HotkeyNativeMethods.SubclassProc _subclassProc;
    private readonly nuint _subclassId = 0x53535452; // SSTR
    private readonly uint _taskbarCreatedMessage;
    private bool _disposed;

    private SystemTrayState _state = new(
        ToolTipText: "ScreenStudio",
        PrimaryActionLabel: "Start Recording",
        PrimaryAction: SystemTrayPrimaryAction.StartRecording,
        IsPrimaryActionEnabled: false,
        CanExit: true);

    public event EventHandler? ShowRequested;
    public event EventHandler? StartRequested;
    public event EventHandler? PauseRequested;
    public event EventHandler? ResumeRequested;
    public event EventHandler? StopRequested;
    public event EventHandler? ExitRequested;

    public SystemTrayController(nint windowHandle, string iconPath)
    {
        if (windowHandle == nint.Zero)
            throw new ArgumentException("A valid window handle is required.", nameof(windowHandle));

        if (!File.Exists(iconPath))
            throw new FileNotFoundException("Tray icon file was not found.", iconPath);

        _windowHandle = windowHandle;
        _icon = new Icon(iconPath);
        _subclassProc = OnWindowMessage;
        _taskbarCreatedMessage = HotkeyNativeMethods.RegisterWindowMessage("TaskbarCreated");

        if (!HotkeyNativeMethods.SetWindowSubclass(_windowHandle, _subclassProc, _subclassId, 0))
            throw new InvalidOperationException("Failed to install the tray window subclass.");

        AddOrUpdateIcon(HotkeyNativeMethods.NIM_ADD);
        AddOrUpdateIcon(HotkeyNativeMethods.NIM_SETVERSION);
    }

    public void Update(SystemTrayState state)
    {
        ThrowIfDisposed();
        _state = state;
        AddOrUpdateIcon(HotkeyNativeMethods.NIM_MODIFY);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        DeleteIcon();
        HotkeyNativeMethods.RemoveWindowSubclass(_windowHandle, _subclassProc, _subclassId);
        _icon.Dispose();
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(SystemTrayController));
    }

    private void AddOrUpdateIcon(uint message)
    {
        var data = CreateNotifyIconData();
        if (message == HotkeyNativeMethods.NIM_SETVERSION)
        {
            data.uVersion = HotkeyNativeMethods.NOTIFYICON_VERSION_4;
        }

        if (!HotkeyNativeMethods.Shell_NotifyIcon(message, ref data))
        {
            int error = Marshal.GetLastWin32Error();
            if (message == HotkeyNativeMethods.NIM_MODIFY)
                return;

            throw new InvalidOperationException($"Shell_NotifyIcon failed with error {error}.");
        }
    }

    private void DeleteIcon()
    {
        var data = CreateNotifyIconData();
        HotkeyNativeMethods.Shell_NotifyIcon(HotkeyNativeMethods.NIM_DELETE, ref data);
    }

    private HotkeyNativeMethods.NOTIFYICONDATA CreateNotifyIconData()
        => new()
        {
            cbSize = (uint)Marshal.SizeOf<HotkeyNativeMethods.NOTIFYICONDATA>(),
            hWnd = _windowHandle,
            uID = TrayIconId,
            uFlags = HotkeyNativeMethods.NIF_MESSAGE | HotkeyNativeMethods.NIF_ICON | HotkeyNativeMethods.NIF_TIP,
            uCallbackMessage = TrayCallbackMessage,
            hIcon = _icon.Handle,
            szTip = NormalizeToolTip(_state.ToolTipText),
            uVersion = HotkeyNativeMethods.NOTIFYICON_VERSION_4,
            szInfo = string.Empty,
            szInfoTitle = string.Empty,
        };

    private static string NormalizeToolTip(string text)
    {
        string normalized = string.IsNullOrWhiteSpace(text) ? "ScreenStudio" : text.Trim();
        return normalized.Length <= MaxToolTipLength
            ? normalized
            : normalized[..MaxToolTipLength];
    }

    private nint OnWindowMessage(
        nint hWnd,
        uint uMsg,
        nuint wParam,
        nint lParam,
        nuint uIdSubclass,
        nuint dwRefData)
    {
        if (_taskbarCreatedMessage != 0 && uMsg == _taskbarCreatedMessage)
        {
            AddOrUpdateIcon(HotkeyNativeMethods.NIM_ADD);
            AddOrUpdateIcon(HotkeyNativeMethods.NIM_SETVERSION);
            return 0;
        }

        if (uMsg == TrayCallbackMessage)
        {
            uint mouseMessage = unchecked((uint)(lParam.ToInt64() & 0xFFFF));
            switch (mouseMessage)
            {
                case HotkeyNativeMethods.WM_LBUTTONUP:
                    ShowRequested?.Invoke(this, EventArgs.Empty);
                    return 0;

                case HotkeyNativeMethods.WM_RBUTTONUP:
                case HotkeyNativeMethods.WM_CONTEXTMENU:
                    ShowContextMenu();
                    return 0;
            }
        }

        return HotkeyNativeMethods.DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    private void ShowContextMenu()
    {
        nint menu = HotkeyNativeMethods.CreatePopupMenu();
        if (menu == nint.Zero)
            return;

        try
        {
            HotkeyNativeMethods.AppendMenu(menu, HotkeyNativeMethods.MF_STRING, (nuint)ShowCommandId, "Open ScreenStudio");
            HotkeyNativeMethods.AppendMenu(
                menu,
                HotkeyNativeMethods.MF_STRING | (_state.IsPrimaryActionEnabled ? 0u : HotkeyNativeMethods.MF_GRAYED),
                (nuint)PrimaryActionCommandId,
                _state.PrimaryActionLabel);
            HotkeyNativeMethods.AppendMenu(
                menu,
                HotkeyNativeMethods.MF_STRING | (CanShowStopAction() ? 0u : HotkeyNativeMethods.MF_GRAYED),
                (nuint)StopCommandId,
                "Stop Recording");
            HotkeyNativeMethods.AppendMenu(menu, HotkeyNativeMethods.MF_SEPARATOR, 0, null);
            HotkeyNativeMethods.AppendMenu(
                menu,
                HotkeyNativeMethods.MF_STRING | (_state.CanExit ? 0u : HotkeyNativeMethods.MF_GRAYED),
                (nuint)ExitCommandId,
                "Exit");

            if (!HotkeyNativeMethods.GetCursorPos(out HotkeyNativeMethods.POINT point))
                return;

            HotkeyNativeMethods.SetForegroundWindow(_windowHandle);
            int command = HotkeyNativeMethods.TrackPopupMenuEx(
                menu,
                HotkeyNativeMethods.TPM_RETURNCMD | HotkeyNativeMethods.TPM_RIGHTBUTTON,
                point.X,
                point.Y,
                _windowHandle,
                0);

            HotkeyNativeMethods.PostMessage(_windowHandle, HotkeyNativeMethods.WM_NULL, 0, 0);
            DispatchCommand(command);
        }
        finally
        {
            HotkeyNativeMethods.DestroyMenu(menu);
        }
    }

    private void DispatchCommand(int command)
    {
        switch (command)
        {
            case ShowCommandId:
                ShowRequested?.Invoke(this, EventArgs.Empty);
                break;

            case PrimaryActionCommandId when _state.IsPrimaryActionEnabled:
                DispatchPrimaryAction();
                break;

            case StopCommandId when CanShowStopAction():
                StopRequested?.Invoke(this, EventArgs.Empty);
                break;

            case ExitCommandId when _state.CanExit:
                ExitRequested?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    private bool CanShowStopAction()
        => _state.PrimaryAction is SystemTrayPrimaryAction.PauseRecording
            or SystemTrayPrimaryAction.ResumeRecording
            or SystemTrayPrimaryAction.StopRecording;

    private void DispatchPrimaryAction()
    {
        switch (_state.PrimaryAction)
        {
            case SystemTrayPrimaryAction.StartRecording:
                StartRequested?.Invoke(this, EventArgs.Empty);
                break;

            case SystemTrayPrimaryAction.PauseRecording:
                PauseRequested?.Invoke(this, EventArgs.Empty);
                break;

            case SystemTrayPrimaryAction.ResumeRecording:
                ResumeRequested?.Invoke(this, EventArgs.Empty);
                break;

            case SystemTrayPrimaryAction.StopRecording:
                StopRequested?.Invoke(this, EventArgs.Empty);
                break;
        }
    }
}
