using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using ScreenStudio.App.Interop;
using ScreenStudio.Core.AppState;

namespace ScreenStudio.App.Hotkeys;

public enum GlobalHotkeyRegistrationState
{
    Active = 0,
    DisabledBySetting = 1,
    RegistrationConflict = 2,
    RuntimeError = 3,
}

public sealed class GlobalHotkeyService : IDisposable
{
    private const nuint SubclassId = 1;
    private const int StartRecordingHotkeyId = 1001;
    private const int StopRecordingHotkeyId = 1002;
    private const int ShowWindowHotkeyId = 1003;
    private const int PauseResumeHotkeyId = 1004;

    private static readonly HotkeyNativeMethods.SubclassProc SubclassProcInstance = SubclassWndProc;

    private readonly Dictionary<GlobalHotkeyAction, GlobalHotkeyRegistrationState> _registrationStates = new()
    {
        [GlobalHotkeyAction.StartRecording] = GlobalHotkeyRegistrationState.DisabledBySetting,
        [GlobalHotkeyAction.StopRecording] = GlobalHotkeyRegistrationState.DisabledBySetting,
        [GlobalHotkeyAction.ShowWindow] = GlobalHotkeyRegistrationState.DisabledBySetting,
        [GlobalHotkeyAction.PauseResume] = GlobalHotkeyRegistrationState.DisabledBySetting,
    };

    private readonly Dictionary<GlobalHotkeyAction, int> _hotkeyIds = new()
    {
        [GlobalHotkeyAction.StartRecording] = StartRecordingHotkeyId,
        [GlobalHotkeyAction.StopRecording] = StopRecordingHotkeyId,
        [GlobalHotkeyAction.ShowWindow] = ShowWindowHotkeyId,
        [GlobalHotkeyAction.PauseResume] = PauseResumeHotkeyId,
    };

    private readonly Dictionary<int, GlobalHotkeyAction> _actionsByHotkeyId = new()
    {
        [StartRecordingHotkeyId] = GlobalHotkeyAction.StartRecording,
        [StopRecordingHotkeyId] = GlobalHotkeyAction.StopRecording,
        [ShowWindowHotkeyId] = GlobalHotkeyAction.ShowWindow,
        [PauseResumeHotkeyId] = GlobalHotkeyAction.PauseResume,
    };

    private readonly HashSet<GlobalHotkeyAction> _registeredActions = [];

    private GCHandle _selfHandle;
    private bool _subclassInstalled;
    private bool _disposed;
    private nint _windowHandle;

    public event Action<GlobalHotkeyAction>? HotkeyPressed;

    public event Action? RegistrationStatesChanged;

    public IReadOnlyDictionary<GlobalHotkeyAction, GlobalHotkeyRegistrationState> RegistrationStates =>
        new ReadOnlyDictionary<GlobalHotkeyAction, GlobalHotkeyRegistrationState>(_registrationStates);

    public void Initialize(nint windowHandle)
    {
        ThrowIfDisposed();

        if (windowHandle == nint.Zero)
            throw new ArgumentException("A valid window handle is required.", nameof(windowHandle));

        if (_windowHandle == windowHandle && _subclassInstalled)
            return;

        if (_subclassInstalled)
            RemoveSubclass();

        _windowHandle = windowHandle;

        if (!_selfHandle.IsAllocated)
            _selfHandle = GCHandle.Alloc(this);

        if (!HotkeyNativeMethods.SetWindowSubclass(
                _windowHandle,
                SubclassProcInstance,
                SubclassId,
                unchecked((nuint)GCHandle.ToIntPtr(_selfHandle))))
        {
            throw new InvalidOperationException("Failed to install the global hotkey message subclass.");
        }

        _subclassInstalled = true;
    }

    public void ApplySettings(GlobalHotkeySettings settings)
    {
        ThrowIfDisposed();

        if (_windowHandle == nint.Zero)
            throw new InvalidOperationException("The hotkey service must be initialized before applying settings.");

        GlobalHotkeySettings normalized = GlobalHotkeySettings.Validate(settings);

        UpdateRegistration(GlobalHotkeyAction.StartRecording, normalized.EnableRecordingHotkeys);
        UpdateRegistration(GlobalHotkeyAction.StopRecording, normalized.EnableRecordingHotkeys);
        UpdateRegistration(GlobalHotkeyAction.PauseResume, normalized.EnableRecordingHotkeys);
        UpdateRegistration(GlobalHotkeyAction.ShowWindow, normalized.EnableShowWindowHotkey);

        RegistrationStatesChanged?.Invoke();
    }

    public GlobalHotkeyRegistrationState GetRegistrationState(GlobalHotkeyAction action) =>
        _registrationStates.TryGetValue(action, out GlobalHotkeyRegistrationState state)
            ? state
            : GlobalHotkeyRegistrationState.RuntimeError;

    public static string GetDisplayChord(GlobalHotkeyAction action) => action switch
    {
        GlobalHotkeyAction.StartRecording => "Ctrl+Shift+F9",
        GlobalHotkeyAction.StopRecording => "Ctrl+Shift+F10",
        GlobalHotkeyAction.ShowWindow => "Ctrl+Shift+F8",
        GlobalHotkeyAction.PauseResume => "Ctrl+Shift+F11",
        _ => string.Empty,
    };

    public void Dispose()
    {
        if (_disposed)
            return;

        UnregisterAll();
        RemoveSubclass();

        if (_selfHandle.IsAllocated)
            _selfHandle.Free();

        _disposed = true;
        GC.SuppressFinalize(this);
    }

    private void UpdateRegistration(GlobalHotkeyAction action, bool shouldRegister)
    {
        if (!shouldRegister)
        {
            Unregister(action);
            _registrationStates[action] = GlobalHotkeyRegistrationState.DisabledBySetting;
            return;
        }

        Unregister(action);

        (uint modifiers, uint virtualKey) = GetChord(action);
        int hotkeyId = _hotkeyIds[action];

        if (HotkeyNativeMethods.RegisterHotKey(_windowHandle, hotkeyId, modifiers, virtualKey))
        {
            _registeredActions.Add(action);
            _registrationStates[action] = GlobalHotkeyRegistrationState.Active;
            return;
        }

        int error = Marshal.GetLastWin32Error();
        _registrationStates[action] = error == HotkeyNativeMethods.ErrorHotkeyAlreadyRegistered
            ? GlobalHotkeyRegistrationState.RegistrationConflict
            : GlobalHotkeyRegistrationState.RuntimeError;
    }

    private void Unregister(GlobalHotkeyAction action)
    {
        if (!_registeredActions.Remove(action))
            return;

        int hotkeyId = _hotkeyIds[action];
        HotkeyNativeMethods.UnregisterHotKey(_windowHandle, hotkeyId);
    }

    private void UnregisterAll()
    {
        foreach (GlobalHotkeyAction action in _registeredActions.ToArray())
            Unregister(action);
    }

    private void RemoveSubclass()
    {
        if (!_subclassInstalled || _windowHandle == nint.Zero)
            return;

        HotkeyNativeMethods.RemoveWindowSubclass(_windowHandle, SubclassProcInstance, SubclassId);
        _subclassInstalled = false;
    }

    private static nint SubclassWndProc(
        nint hWnd,
        uint uMsg,
        nuint wParam,
        nint lParam,
        nuint uIdSubclass,
        nuint dwRefData)
    {
        if (uMsg == HotkeyNativeMethods.WM_HOTKEY && dwRefData != 0)
        {
            GCHandle handle = GCHandle.FromIntPtr(unchecked((nint)dwRefData));
            if (handle.Target is GlobalHotkeyService service)
                service.OnWindowMessage(wParam);
        }

        return HotkeyNativeMethods.DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    private void OnWindowMessage(nuint wParam)
    {
        int hotkeyId = unchecked((int)wParam);
        if (_actionsByHotkeyId.TryGetValue(hotkeyId, out GlobalHotkeyAction action))
            HotkeyPressed?.Invoke(action);
    }

    private static (uint Modifiers, uint VirtualKey) GetChord(GlobalHotkeyAction action) => action switch
    {
        GlobalHotkeyAction.StartRecording => (HotkeyNativeMethods.MOD_CONTROL | HotkeyNativeMethods.MOD_SHIFT, 0x78),
        GlobalHotkeyAction.StopRecording => (HotkeyNativeMethods.MOD_CONTROL | HotkeyNativeMethods.MOD_SHIFT, 0x79),
        GlobalHotkeyAction.ShowWindow => (HotkeyNativeMethods.MOD_CONTROL | HotkeyNativeMethods.MOD_SHIFT, 0x77),
        GlobalHotkeyAction.PauseResume => (HotkeyNativeMethods.MOD_CONTROL | HotkeyNativeMethods.MOD_SHIFT, 0x7A),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unsupported hotkey action."),
    };

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
