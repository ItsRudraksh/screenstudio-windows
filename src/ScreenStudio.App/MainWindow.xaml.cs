using System.Diagnostics;
using System.Collections.ObjectModel;
using DrawingIcon = System.Drawing.Icon;
using DrawingBitmap = System.Drawing.Bitmap;
using DrawingGraphics = System.Drawing.Graphics;
using DrawingPixelFormat = System.Drawing.Imaging.PixelFormat;
using DrawingSize = System.Drawing.Size;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using ScreenStudio.App.Hotkeys;
using ScreenStudio.App.Interop;
using ScreenStudio.App.Shell;
using ScreenStudio.Core.AppState;
using ScreenStudio.Core.Capture;
using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.Presets;
using ScreenStudio.Core.Session;
using Windows.Foundation;
using Windows.Graphics.Capture;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace ScreenStudio.App;

/// <summary>
/// MainWindow code-behind. Connects the WinUI 3 UI to RecordingSession from ScreenStudio.Core.
///
/// Threading:
///   - Button handlers run on the UI thread.
///   - PreviewFrameReady fires on the WGC frame thread → marshalled to UI via DispatcherQueue.
///   - Status timer fires on UI thread via DispatcherTimer.
/// </summary>
public sealed partial class MainWindow : Window
{
    private enum RecordingCommandState
    {
        IdleUnarmed,
        IdleArmed,
        Starting,
        Recording,
        Pausing,
        Paused,
        Resuming,
        Stopping,
        Faulted,
    }

    private enum RecordingTrigger
    {
        UiButton,
        GlobalHotkey,
        Tray,
    }

    private readonly record struct PreviewSurfaceLayout(double OffsetX, double OffsetY, double Width, double Height);

    private RecordingSession? _session;
    private DispatcherTimer? _statusTimer;
    private string _lastOutputDir = string.Empty;
    private string _lastOpenableSessionDir = string.Empty;
    private IReadOnlyList<CameraDeviceInfo>? _availableCameras;
    private GraphicsCaptureItem? _selectedCaptureItem;
    private string? _initializedWebcamDeviceId;
    private ExportSettings _preRecordingSettings = new();
    private IReadOnlyList<ExportPresetSummary> _preRecordingPresetSummaries = Array.Empty<ExportPresetSummary>();
    private string? _selectedPreRecordingPresetId;
    private bool _isSyncingProjectSettingsUi;
    private bool _projectSettingsReady;
    private bool _isRefreshingSessionLibrary;
    private bool _isSyncingSessionLibrarySelection;
    private bool _isSyncingHotkeySettingsUi;
    private bool _isUpdatingRecordToggle;
    private bool _isStartingRecording;
    private bool _isStoppingRecording;
    private bool _isPausingRecording;
    private bool _isResumingRecording;
    private bool _hasRecordingFault;
    private int _interruptedSessionCount;
    private bool _isRecordingRegionSelectionArmed;
    private bool _isRecordingRegionDragging;
    private SessionLibraryEntry? _selectedSessionEntry;
    private string? _recordingStatusOverride;
    private string? _quickAccessStatusOverride;
    private OutputRectF? _selectedRecordingRegionRect;
    private OutputRectF? _recordingRegionPreviewRect;
    private RecordingRegionContract? _recordingRegionContract;
    private RecordingCaptureIntentContract? _recordingCaptureIntent;
    private Point _recordingRegionDragStartPoint;
    private GlobalHotkeySettings _globalHotkeySettings = GlobalHotkeySettings.CreateDefault();
    private SessionLibraryUiState _sessionLibraryUiState = new();
    private readonly ObservableCollection<SessionLibraryEntry> _sessionLibraryEntries = new();
    private int _sessionLibraryRefreshVersion;
    private nint _windowHandle;
    private bool _allowActualClose;
    private DrawingIcon? _windowIcon;
    private CommandPaletteDialog? _commandPaletteDialog;

    // UI thread dispatcher (used from non-UI threads to update controls)
    private readonly DispatcherQueue _dispatcher;
    private readonly ExportPresetStore _presetStore;
    private readonly PreRecordingProjectSettingsStore _preRecordingSettingsStore;
    private readonly GlobalHotkeySettingsStore _globalHotkeySettingsStore;
    private readonly SessionLibraryDiscoveryService _sessionLibraryDiscoveryService;
    private readonly SessionLibraryThumbnailProvider _sessionLibraryThumbnailProvider;
    private readonly SessionLibraryUiStateStore _sessionLibraryUiStateStore;
    private readonly SessionVideoImportService _sessionVideoImportService;
    private readonly SessionPackageExportService _sessionPackageExportService;
    private readonly SessionPackageImportService _sessionPackageImportService;
    private GlobalHotkeyService? _globalHotkeyService;
    private SystemTrayController? _systemTrayController;

    public MainWindow()
    {
        InitializeComponent();

        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _presetStore = ExportPresetStore.CreateDefault();
        _preRecordingSettingsStore = PreRecordingProjectSettingsStore.CreateDefault();
        _globalHotkeySettingsStore = GlobalHotkeySettingsStore.CreateDefault();
        _sessionLibraryDiscoveryService = SessionLibraryDiscoveryService.CreateDefault();
        _sessionLibraryThumbnailProvider = new SessionLibraryThumbnailProvider();
        _sessionLibraryUiStateStore = SessionLibraryUiStateStore.CreateDefault();
        _sessionVideoImportService = SessionVideoImportService.CreateDefault();
        _sessionPackageExportService = new SessionPackageExportService();
        _sessionPackageImportService = SessionPackageImportService.CreateDefault();
        _windowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        InitializeWindowIcon();

        // Expand window to a comfortable default size
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1100, 720));
        AppWindow.Closing += OnAppWindowClosing;
        Closed += OnWindowClosed;

        InitializePreRecordingProjectSettings();
        InitializeGlobalHotkeySettings();
        InitializeSessionLibrary();
        InitializeGlobalHotkeys();
        InitializeSystemTray();
        RefreshPrimaryActionStates();
        RefreshWindowStatePresentation();

        // Populate camera list asynchronously on startup
        _ = LoadCamerasAsync();
    }

    // ── Target picker ──────────────────────────────────────────────────────────

    private async void OnPickTarget(object sender, RoutedEventArgs e)
    {
        try
        {
            // Show the OS capture picker (Win10 1903+)
            var picker = new GraphicsCapturePicker();

            // Associate picker with the current HWND (required on .NET)
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

            GraphicsCaptureItem? item = await picker.PickSingleItemAsync();
            if (item is null) return;   // user cancelled

            _selectedCaptureItem = item;
            ValidateRecordingRegionForSelectedTarget(showStatus: true);
            await InitializeRecordingSessionAsync(item);

            _hasRecordingFault = false;
            _recordingStatusOverride = null;
            RefreshProjectSettingsSummary();
            RefreshRecordingRegionUi();
            RefreshPrimaryActionStates();
            RefreshWindowStatePresentation();

            // Show preview image, hide placeholder
            PreviewPlaceholder.Visibility = Visibility.Collapsed;
            PreviewImage.Visibility       = Visibility.Visible;
        }
        catch (Exception ex)
        {
            await ShowErrorAsync("Failed to select capture target", ex.Message);
            // If it's a camera permission error, guide the user
            if (ex is UnauthorizedAccessException || ex.Message.Contains("camera", StringComparison.OrdinalIgnoreCase))
            {
                await ShowErrorAsync("Camera Access Denied",
                    "ScreenStudio cannot access the camera.\n\n" +
                    "Please enable camera access in:\n" +
                    "Settings → Privacy & Security → Camera → Let desktop apps access your camera");
            }
        }
    }

    // ── Recording toggle ───────────────────────────────────────────────────────

    private async void OnRecordStart(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingRecordToggle)
            return;

        await TryStartRecordingAsync(RecordingTrigger.UiButton);
    }


    private async void OnRecordStop(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingRecordToggle)
            return;

        await TryStopRecordingAsync(RecordingTrigger.UiButton);
    }

    private async void OnPauseResumeClick(object sender, RoutedEventArgs e)
        => await TryTogglePauseResumeAsync(RecordingTrigger.UiButton);

    private async void OnCommandPaletteInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await ShowCommandPaletteAsync();
    }

    // ── Camera management ─────────────────────────────────────────────────────

    private async Task LoadCamerasAsync()
    {
        try
        {
            _availableCameras = await WebcamCapture.GetAvailableCamerasAsync();
            CameraCombo.ItemsSource       = _availableCameras;
            CameraCombo.DisplayMemberPath = nameof(CameraDeviceInfo.FriendlyName);
            WebcamStatusText.Text = _availableCameras.Count == 0
                ? "No cameras found"
                : $"{_availableCameras.Count} camera(s) found";
        }
        catch (Exception ex)
        {
            WebcamStatusText.Text = $"Camera list error: {ex.Message}";
        }
    }

    private async void OnRefreshCameras(object sender, RoutedEventArgs e)
    {
        CameraCombo.ItemsSource = null;
        WebcamStatusText.Text = "Searching…";
        await LoadCamerasAsync();
    }

    private void OnWebcamToggled(object sender, RoutedEventArgs e)
    {
        bool enabled = WebcamToggle.IsOn;
        CameraCombo.IsEnabled          = enabled;
        RefreshCamerasButton.IsEnabled = enabled;
        WebcamStatusText.Text = enabled ? "Select a camera above" : "";
    }

    private void OnCameraSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WebcamToggle.IsOn && CameraCombo.SelectedItem is CameraDeviceInfo info)
            WebcamStatusText.Text = $"Selected: {info.FriendlyName}";
    }

    /// <summary>Returns the selected camera device ID, or null if webcam is disabled.</summary>
    private string? GetSelectedCameraId()
    {
        if (!WebcamToggle.IsOn) return null;
        if (CameraCombo.SelectedItem is CameraDeviceInfo info)
            return info.DeviceId;
        return null;
    }

    private async Task InitializeRecordingSessionAsync(GraphicsCaptureItem item)
    {
        _session?.Dispose();
        _session = new RecordingSession();
        _session.PreviewFrameReady += OnPreviewFrameReady;

        string? webcamDeviceId = GetSelectedCameraId();
        await _session.InitializeAsync(
            item,
            targetFps: 60,
            bitrateMbps: 20,
            webcamDeviceId: webcamDeviceId);

        _initializedWebcamDeviceId = webcamDeviceId;
    }

    private void InitializeGlobalHotkeySettings()
    {
        _globalHotkeySettings = _globalHotkeySettingsStore.LoadOrDefault();
        SyncQuickAccessControlsFromState();
    }

    private void InitializeGlobalHotkeys()
    {
        try
        {
            _globalHotkeyService = new GlobalHotkeyService();
            _globalHotkeyService.HotkeyPressed += OnGlobalHotkeyPressed;
            _globalHotkeyService.RegistrationStatesChanged += OnHotkeyRegistrationStatesChanged;
            _globalHotkeyService.Initialize(_windowHandle);
            ApplyGlobalHotkeySettings();
        }
        catch (Exception ex)
        {
            _quickAccessStatusOverride = $"Global hotkeys unavailable: {ex.Message}";
            RefreshWindowStatePresentation();
        }
    }

    private void SyncQuickAccessControlsFromState()
    {
        _isSyncingHotkeySettingsUi = true;
        try
        {
            RecordingHotkeysToggle.IsOn = _globalHotkeySettings.EnableRecordingHotkeys;
            ShowWindowHotkeyToggle.IsOn = _globalHotkeySettings.EnableShowWindowHotkey;
        }
        finally
        {
            _isSyncingHotkeySettingsUi = false;
        }
    }

    private void SaveGlobalHotkeySettings()
    {
        try
        {
            _globalHotkeySettingsStore.Save(_globalHotkeySettings);
        }
        catch (Exception ex)
        {
            _quickAccessStatusOverride = $"Could not save hotkey settings: {ex.Message}";
        }
    }

    private void ApplyGlobalHotkeySettings()
    {
        if (_globalHotkeyService is null)
        {
            RefreshWindowStatePresentation();
            return;
        }

        try
        {
            _globalHotkeyService.ApplySettings(_globalHotkeySettings);
            _quickAccessStatusOverride = null;
        }
        catch (Exception ex)
        {
            _quickAccessStatusOverride = $"Global hotkeys unavailable: {ex.Message}";
        }

        RefreshWindowStatePresentation();
    }

    private void OnGlobalHotkeyPressed(GlobalHotkeyAction action)
    {
        _dispatcher.TryEnqueue(() => _ = HandleGlobalHotkeyAsync(action));
    }

    private void OnHotkeyRegistrationStatesChanged()
    {
        _dispatcher.TryEnqueue(RefreshWindowStatePresentation);
    }

    private async Task HandleGlobalHotkeyAsync(GlobalHotkeyAction action)
    {
        switch (action)
        {
            case GlobalHotkeyAction.StartRecording:
                await TryStartRecordingAsync(RecordingTrigger.GlobalHotkey);
                break;

            case GlobalHotkeyAction.StopRecording:
                await TryStopRecordingAsync(RecordingTrigger.GlobalHotkey);
                break;

            case GlobalHotkeyAction.ShowWindow:
                RestoreAndActivateWindow();
                break;

            case GlobalHotkeyAction.PauseResume:
                await TryTogglePauseResumeAsync(RecordingTrigger.GlobalHotkey);
                break;
        }
    }

    private void InitializeWindowIcon()
    {
        string iconPath = GetApplicationIconPath();
        if (!File.Exists(iconPath) || _windowHandle == nint.Zero)
            return;

        try
        {
            _windowIcon = new DrawingIcon(iconPath);
            HotkeyNativeMethods.SendMessage(_windowHandle, HotkeyNativeMethods.WM_SETICON, HotkeyNativeMethods.ICON_SMALL, _windowIcon.Handle);
            HotkeyNativeMethods.SendMessage(_windowHandle, HotkeyNativeMethods.WM_SETICON, HotkeyNativeMethods.ICON_BIG, _windowIcon.Handle);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MainWindow] Window icon initialization failed: {ex.Message}");
        }
    }

    private void InitializeSystemTray()
    {
        string iconPath = GetApplicationIconPath();
        if (!File.Exists(iconPath))
            return;

        try
        {
            _systemTrayController = new SystemTrayController(_windowHandle, iconPath);
            _systemTrayController.ShowRequested += OnTrayShowRequested;
            _systemTrayController.StartRequested += OnTrayStartRequested;
            _systemTrayController.PauseRequested += OnTrayPauseRequested;
            _systemTrayController.ResumeRequested += OnTrayResumeRequested;
            _systemTrayController.StopRequested += OnTrayStopRequested;
            _systemTrayController.ExitRequested += OnTrayExitRequested;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MainWindow] System tray initialization failed: {ex}");
            _systemTrayController = null;
        }
    }

    private static string GetApplicationIconPath()
        => Path.Combine(AppContext.BaseDirectory, "Assets", "icon", "icon.ico");

    private void OnTrayShowRequested(object? sender, EventArgs e)
        => RestoreAndActivateWindow();

    private void OnTrayStartRequested(object? sender, EventArgs e)
        => _ = TryStartRecordingAsync(RecordingTrigger.Tray);

    private void OnTrayPauseRequested(object? sender, EventArgs e)
        => _ = TryPauseRecordingAsync(RecordingTrigger.Tray);

    private void OnTrayResumeRequested(object? sender, EventArgs e)
        => _ = TryResumeRecordingAsync(RecordingTrigger.Tray);

    private void OnTrayStopRequested(object? sender, EventArgs e)
        => _ = TryStopRecordingAsync(RecordingTrigger.Tray);

    private void OnTrayExitRequested(object? sender, EventArgs e)
        => TryExitApplication();

    private void TryExitApplication()
    {
        if (!CanExitApplicationFromTray(GetRecordingCommandState()))
            return;

        DisposeSystemTray();
        _allowActualClose = true;
        Close();
    }

    private async Task TryStartRecordingAsync(RecordingTrigger trigger)
    {
        RecordingCommandState state = GetRecordingCommandState();
        if (state is RecordingCommandState.Starting or RecordingCommandState.Recording or RecordingCommandState.Stopping)
            return;

        if (_selectedCaptureItem is null)
        {
            HandleUnarmedStartAttempt(trigger);
            return;
        }

        RecordingRegionContract? recordingRegion = null;
        RecordingCaptureIntentContract? recordingCaptureIntent = null;
        if (PartialRecordingAreaToggle.IsOn)
        {
            if (!TryResolveRecordingRegionSelectionForCurrentTarget(
                    _recordingCaptureIntent,
                    _recordingRegionContract,
                    out recordingCaptureIntent,
                    out recordingRegion,
                    out OutputRectF? resolvedRegion,
                    out bool selectionChanged,
                    out string? failureMessage))
            {
                _recordingStatusOverride = failureMessage ?? "Choose a recording region before starting recording.";
                if (trigger is RecordingTrigger.GlobalHotkey or RecordingTrigger.Tray)
                    RestoreAndActivateWindow();

                RefreshPrimaryActionStates();
                RefreshWindowStatePresentation();
                return;
            }

            ApplyResolvedRecordingRegionSelection(recordingCaptureIntent, recordingRegion, resolvedRegion);

            if (selectionChanged)
                SetProjectSettingsStatus("Region selection was refreshed for the current display. New region-mode recordings will capture only the selected area.");
        }

        _isStartingRecording = true;
        _hasRecordingFault = false;
        _recordingStatusOverride = null;
        RefreshPrimaryActionStates();
        RefreshWindowStatePresentation();

        try
        {
            if (_session is null
                || !string.Equals(GetSelectedCameraId(), _initializedWebcamDeviceId, StringComparison.Ordinal))
            {
                await InitializeRecordingSessionAsync(_selectedCaptureItem);
            }

            if (_session is null)
            {
                HandleUnarmedStartAttempt(trigger);
                return;
            }

            ExportSettings recordingSettings = BuildRecordingStartSettings(recordingRegion, recordingCaptureIntent);
            await _session.StartRecordingAsync(recordingSettings, recordingRegion, recordingCaptureIntent);
            EnsureStatusTimerRunning();

            if (GetSelectedCameraId() is not null)
                WebcamStatusText.Text = "📷 Camera recording";

            RefreshProjectSettingsSummary();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MainWindow] StartRecording failed: {ex}");
            _hasRecordingFault = true;
            _recordingStatusOverride = $"Error: {ex.Message}";
        }
        finally
        {
            _isStartingRecording = false;
            RefreshPrimaryActionStates();
            RefreshWindowStatePresentation();
        }
    }

    private async Task TryStopRecordingAsync(RecordingTrigger trigger)
    {
        RecordingCommandState state = GetRecordingCommandState();
        if (state is not RecordingCommandState.Recording and not RecordingCommandState.Paused || _session is null)
            return;

        _isStoppingRecording = true;
        _hasRecordingFault = false;
        _recordingStatusOverride = null;
        StopStatusTimer();
        RefreshPrimaryActionStates();
        RefreshWindowStatePresentation();

        try
        {
            await _session.StopRecordingAsync();

            _lastOutputDir = _session.OutputDirectory;
            RememberLastOpenableSessionDirectory(_lastOutputDir);

            WebcamStatusText.Text = WebcamToggle.IsOn ? "Select a camera above" : string.Empty;
            await RefreshSessionLibraryAsync(_lastOutputDir);
            _recordingStatusOverride = $"Saved — {_lastOutputDir}";
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MainWindow] StopRecording failed: {ex}");
            _hasRecordingFault = true;
            _recordingStatusOverride = $"Error during finalization: {ex.Message}";
            if (_session is not null)
            {
                _lastOutputDir = _session.OutputDirectory;
                await RefreshSessionLibraryAsync(_lastOutputDir);
            }
        }
        finally
        {
            _isStoppingRecording = false;
            RefreshPrimaryActionStates();
            RefreshWindowStatePresentation();
        }
    }

    private Task TryTogglePauseResumeAsync(RecordingTrigger trigger)
    {
        RecordingCommandState state = GetRecordingCommandState();
        return state switch
        {
            RecordingCommandState.Recording => TryPauseRecordingAsync(trigger),
            RecordingCommandState.Paused => TryResumeRecordingAsync(trigger),
            _ => Task.CompletedTask,
        };
    }

    private async Task TryPauseRecordingAsync(RecordingTrigger trigger)
    {
        RecordingCommandState state = GetRecordingCommandState();
        if (state is not RecordingCommandState.Recording || _session is null)
            return;

        _isPausingRecording = true;
        _recordingStatusOverride = null;
        RefreshPrimaryActionStates();
        RefreshWindowStatePresentation();

        try
        {
            await _session.PauseRecordingAsync();
            _recordingStatusOverride = "Recording paused.";
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MainWindow] PauseRecording failed: {ex}");
            _hasRecordingFault = true;
            _recordingStatusOverride = $"Error while pausing: {ex.Message}";
            if (trigger is RecordingTrigger.GlobalHotkey or RecordingTrigger.Tray)
                RestoreAndActivateWindow();
        }
        finally
        {
            _isPausingRecording = false;
            RefreshPrimaryActionStates();
            RefreshWindowStatePresentation();
        }
    }

    private async Task TryResumeRecordingAsync(RecordingTrigger trigger)
    {
        RecordingCommandState state = GetRecordingCommandState();
        if (state is not RecordingCommandState.Paused || _session is null)
            return;

        _isResumingRecording = true;
        _recordingStatusOverride = null;
        RefreshPrimaryActionStates();
        RefreshWindowStatePresentation();

        try
        {
            await _session.ResumeRecordingAsync();
            _recordingStatusOverride = "Recording resumed.";
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MainWindow] ResumeRecording failed: {ex}");
            _hasRecordingFault = true;
            _recordingStatusOverride = $"Error while resuming: {ex.Message}";
            if (trigger is RecordingTrigger.GlobalHotkey or RecordingTrigger.Tray)
                RestoreAndActivateWindow();
        }
        finally
        {
            _isResumingRecording = false;
            RefreshPrimaryActionStates();
            RefreshWindowStatePresentation();
        }
    }

    private void HandleUnarmedStartAttempt(RecordingTrigger trigger)
    {
        _recordingStatusOverride = "Select a capture target before starting recording.";
        if (trigger is RecordingTrigger.GlobalHotkey or RecordingTrigger.Tray)
            RestoreAndActivateWindow();

        RefreshPrimaryActionStates();
        RefreshWindowStatePresentation();
    }

    private void InitializePreRecordingProjectSettings()
    {
        _preRecordingSettings = _preRecordingSettingsStore.LoadOrDefault();
        LoadPreRecordingPresets();
        SyncProjectSettingsControlsFromState();
        RefreshProjectSettingsSummary();
        RefreshRecordingRegionUi();
        _projectSettingsReady = true;
    }

    private void LoadPreRecordingPresets()
    {
        var result = _presetStore.List();
        _preRecordingPresetSummaries = result.Presets;

        if (_selectedPreRecordingPresetId is not null
            && !_preRecordingPresetSummaries.Any(p => string.Equals(p.PresetId, _selectedPreRecordingPresetId, StringComparison.Ordinal)))
        {
            _selectedPreRecordingPresetId = null;
        }

        bool previousSyncState = _isSyncingProjectSettingsUi;
        _isSyncingProjectSettingsUi = true;
        try
        {
            PreRecordingPresetCombo.ItemsSource = _preRecordingPresetSummaries;
            PreRecordingPresetCombo.SelectedItem = _preRecordingPresetSummaries
                .FirstOrDefault(p => string.Equals(p.PresetId, _selectedPreRecordingPresetId, StringComparison.Ordinal));
        }
        finally
        {
            _isSyncingProjectSettingsUi = previousSyncState;
        }

        if (result.Warnings.Count > 0)
            SetProjectSettingsStatus($"Skipped {result.Warnings.Count} invalid preset file(s).");
        else if (string.IsNullOrWhiteSpace(ProjectSettingsStatusText.Text))
            SetProjectSettingsStatus(null);
    }

    private void SyncProjectSettingsControlsFromState()
    {
        _isSyncingProjectSettingsUi = true;
        try
        {
            PreRecordingPlatformPresetCombo.SelectedIndex = (int)_preRecordingSettings.PlatformExportPreset;
            PreRecordingLayoutCombo.SelectedIndex = (int)_preRecordingSettings.OutputLayoutPreset;
            PreRecordingPresetCombo.SelectedItem = _preRecordingPresetSummaries
                .FirstOrDefault(p => string.Equals(p.PresetId, _selectedPreRecordingPresetId, StringComparison.Ordinal));
        }
        finally
        {
            _isSyncingProjectSettingsUi = false;
        }
    }

    private void OnPreRecordingPresetSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_projectSettingsReady || _isSyncingProjectSettingsUi)
            return;

        if (PreRecordingPresetCombo.SelectedItem is not ExportPresetSummary summary)
            return;

        try
        {
            _preRecordingSettings = _presetStore.Load(summary.PresetId).Settings.Clone();
            _selectedPreRecordingPresetId = summary.PresetId;
            SyncProjectSettingsControlsFromState();
            SavePreRecordingSettings();
            RefreshProjectSettingsSummary();
            SetProjectSettingsStatus($"Loaded preset \"{summary.Name}\".");
        }
        catch (Exception ex)
        {
            SetProjectSettingsStatus($"Preset load failed: {ex.Message}");
            LoadPreRecordingPresets();
        }
    }

    private void OnPreRecordingPlatformPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_projectSettingsReady || _isSyncingProjectSettingsUi)
            return;

        ApplySelectedPreRecordingPlatformPreset();
        ClearSelectedPreRecordingPreset();
        SavePreRecordingSettings();
        RefreshProjectSettingsSummary();
    }

    private void OnPreRecordingLayoutChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_projectSettingsReady || _isSyncingProjectSettingsUi)
            return;

        _preRecordingSettings.OutputLayoutPreset = (OutputLayoutPreset)PreRecordingLayoutCombo.SelectedIndex;
        MaybeResetPreRecordingPlatformPreset();
        ClearSelectedPreRecordingPreset();
        SavePreRecordingSettings();
        RefreshProjectSettingsSummary();
    }

    private void ApplySelectedPreRecordingPlatformPreset()
    {
        var preset = (PlatformExportPreset)PreRecordingPlatformPresetCombo.SelectedIndex;
        if (preset == PlatformExportPreset.Custom)
        {
            _preRecordingSettings.PlatformExportPreset = PlatformExportPreset.Custom;
            return;
        }

        var defaults = PlatformExportPresetResolver.Resolve(preset);
        _preRecordingSettings.PlatformExportPreset = preset;
        _preRecordingSettings.OutputLayoutPreset = defaults.LayoutPreset;
        _preRecordingSettings.OutputWidth = defaults.OutputWidth;
        _preRecordingSettings.OutputHeight = defaults.OutputHeight;
        _preRecordingSettings.OutputFps = defaults.OutputFps;
        _preRecordingSettings.OutputBitrateMbps = defaults.OutputBitrateMbps;
        _preRecordingSettings.OutputFormat = defaults.OutputFormat;
        SyncProjectSettingsControlsFromState();
    }

    private void MaybeResetPreRecordingPlatformPreset()
    {
        if (PreRecordingPlatformPresetCombo.SelectedIndex == 0)
        {
            _preRecordingSettings.PlatformExportPreset = PlatformExportPreset.Custom;
            return;
        }

        _isSyncingProjectSettingsUi = true;
        try
        {
            PreRecordingPlatformPresetCombo.SelectedIndex = 0;
        }
        finally
        {
            _isSyncingProjectSettingsUi = false;
        }

        _preRecordingSettings.PlatformExportPreset = PlatformExportPreset.Custom;
    }

    private void ClearSelectedPreRecordingPreset()
    {
        if (_selectedPreRecordingPresetId is null)
            return;

        _selectedPreRecordingPresetId = null;
        _isSyncingProjectSettingsUi = true;
        try
        {
            PreRecordingPresetCombo.SelectedItem = null;
        }
        finally
        {
            _isSyncingProjectSettingsUi = false;
        }
    }

    private void SavePreRecordingSettings()
    {
        try
        {
            _preRecordingSettingsStore.Save(_preRecordingSettings);
        }
        catch (Exception ex)
        {
            SetProjectSettingsStatus($"Could not save defaults: {ex.Message}");
        }
    }

    private void RefreshProjectSettingsSummary()
    {
        string presetLabel = _preRecordingSettings.PlatformExportPreset switch
        {
            PlatformExportPreset.YouTube => "YouTube",
            PlatformExportPreset.X => "Twitter / X",
            PlatformExportPreset.Shorts => "Shorts",
            PlatformExportPreset.Reels => "Reels",
            _ => "Custom",
        };

        string layoutLabel = _preRecordingSettings.OutputLayoutPreset switch
        {
            OutputLayoutPreset.Vertical9x16 => "Vertical 9:16",
            _ => "Source default",
        };

        string formatLabel = _preRecordingSettings.OutputFormat == ExportFormat.Gif ? "GIF" : "MP4";
        string regionModeSuffix = PartialRecordingAreaToggle.IsOn && (_recordingCaptureIntent is not null || _recordingRegionContract is not null)
            ? " · Region mode"
            : string.Empty;

        if (_selectedCaptureItem is not null)
        {
            var plan = ExportRenderPlanResolver.Resolve(
                _preRecordingSettings,
                sourceFps: 60,
                sourceWidth: _selectedCaptureItem.Size.Width,
                sourceHeight: _selectedCaptureItem.Size.Height);

            ProjectSettingsSummaryText.Text =
                $"{presetLabel} · {layoutLabel} · {plan.OutputWidth} x {plan.OutputHeight} · {formatLabel} · {plan.RenderFps} fps · {_preRecordingSettings.OutputBitrateMbps} Mbps{regionModeSuffix}";
            return;
        }

        string outputSize = _preRecordingSettings.OutputWidth > 0 && _preRecordingSettings.OutputHeight > 0
            ? $"{_preRecordingSettings.OutputWidth} x {_preRecordingSettings.OutputHeight}"
            : "Auto size";

        string fpsLabel = _preRecordingSettings.OutputFormat == ExportFormat.Gif
            ? $"{Math.Max(1, _preRecordingSettings.Gif?.Fps ?? 12)} fps"
            : _preRecordingSettings.OutputFps > 0
                ? $"{_preRecordingSettings.OutputFps} fps"
                : "Source fps";

        ProjectSettingsSummaryText.Text =
            $"{presetLabel} · {layoutLabel} · {outputSize} · {formatLabel} · {fpsLabel} · {_preRecordingSettings.OutputBitrateMbps} Mbps{regionModeSuffix}";
    }

    private void SetProjectSettingsStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            ProjectSettingsStatusText.Text = string.Empty;
            ProjectSettingsStatusText.Visibility = Visibility.Collapsed;
            return;
        }

        ProjectSettingsStatusText.Text = status;
        ProjectSettingsStatusText.Visibility = Visibility.Visible;
    }

    private void OnPartialRecordingAreaToggled(object sender, RoutedEventArgs e)
    {
        if (_isSyncingProjectSettingsUi)
            return;

        if (!PartialRecordingAreaToggle.IsOn)
        {
            ClearRecordingRegionSelection(keepToggleState: true, updateStatus: false);
            RefreshRecordingRegionUi();
            return;
        }

        ValidateRecordingRegionForSelectedTarget(showStatus: false);
        RefreshRecordingRegionUi();
    }

    private async void OnSelectRecordingAreaClick(object sender, RoutedEventArgs e)
    {
        if (!PartialRecordingAreaToggle.IsOn)
            return;

        if (_selectedCaptureItem is null)
        {
            SetProjectSettingsStatus("Pick a capture target before choosing a recording region.");
            RefreshRecordingRegionUi();
            return;
        }

        if (!DisplayMonitorCatalog.TryResolveForCaptureItem(_selectedCaptureItem, out DisplayMonitorSnapshot targetDisplay))
        {
            SetProjectSettingsStatus("Could not resolve the selected display for region mode. Pick the display again and retry.");
            RefreshRecordingRegionUi();
            return;
        }

        IReadOnlyList<DisplayMonitorSnapshot> displays = DisplayMonitorCatalog.Enumerate();
        Int32Rect virtualBounds = DisplayMonitorCatalog.GetVirtualBounds(displays);
        RegionPickerResult result;
        string? pickerBackgroundPath = null;

        try
        {
            SetMainWindowExcludedFromCapture(true);
            await Task.Delay(50);
            pickerBackgroundPath = CaptureRegionPickerBackground(virtualBounds);

            var picker = new RegionPickerWindow(
                targetDisplay,
                virtualBounds,
                _selectedRecordingRegionRect,
                pickerBackgroundPath);

            result = await picker.PickAsync();
        }
        finally
        {
            SetMainWindowExcludedFromCapture(false);
            TryDeleteTemporaryFile(pickerBackgroundPath);
            RestoreAndActivateWindow();
        }

        if (!result.Confirmed || !result.NormalizedRegion.HasValue)
        {
            RefreshRecordingRegionUi();
            return;
        }

        OutputRectF normalizedRegion = NormalizeRecordingRegionRect(result.NormalizedRegion.Value);
        RecordingCaptureIntentContract captureIntent = BuildRecordingCaptureIntent(targetDisplay, normalizedRegion);
        RecordingRegionContract recordingRegion = captureIntent.ToRecordingRegionContract(
            _selectedCaptureItem.DisplayName,
            _selectedCaptureItem.Size.Width,
            _selectedCaptureItem.Size.Height);
        ApplyResolvedRecordingRegionSelection(captureIntent, recordingRegion, recordingRegion.ToNormalizedRect());
        SetProjectSettingsStatus("Region selected. New region-mode recordings will capture only the selected area.");
        RefreshRecordingRegionUi();
    }

    private static string CaptureRegionPickerBackground(Int32Rect virtualBounds)
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            $"screenstudio-region-picker-{Guid.NewGuid():N}.png");

        using DrawingBitmap bitmap = CaptureVirtualDesktopBitmap(virtualBounds);
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        return path;
    }

    private static DrawingBitmap CaptureVirtualDesktopBitmap(Int32Rect bounds)
    {
        var bitmap = new DrawingBitmap(bounds.Width, bounds.Height, DrawingPixelFormat.Format32bppArgb);
        using DrawingGraphics graphics = DrawingGraphics.FromImage(bitmap);
        graphics.CopyFromScreen(
            bounds.X,
            bounds.Y,
            0,
            0,
            new DrawingSize(bounds.Width, bounds.Height),
            System.Drawing.CopyPixelOperation.SourceCopy);
        return bitmap;
    }

    private static void TryDeleteTemporaryFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        try
        {
            File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup for the temporary picker screenshot.
        }
    }

    private void SetMainWindowExcludedFromCapture(bool exclude)
    {
        if (_windowHandle == nint.Zero)
            return;

        uint affinity = exclude
            ? HotkeyNativeMethods.WDA_EXCLUDEFROMCAPTURE
            : HotkeyNativeMethods.WDA_NONE;

        if (!HotkeyNativeMethods.SetWindowDisplayAffinity(_windowHandle, affinity))
        {
            int error = Marshal.GetLastWin32Error();
            Debug.WriteLine($"[MainWindow] SetWindowDisplayAffinity({affinity}) failed with {error}.");
        }
    }

    private void OnClearRecordingAreaClick(object sender, RoutedEventArgs e)
    {
        ClearRecordingRegionSelection(keepToggleState: true, updateStatus: false);
        RefreshRecordingRegionUi();
    }

    private void RefreshRecordingRegionUi()
    {
        PartialRecordingAreaStatusText.Text = BuildRecordingRegionStatusText();
        UpdateRecordingRegionOverlay();
        RefreshProjectSettingsSummary();
        RefreshPrimaryActionStates();
    }

    private void ClearRecordingRegionSelection(bool keepToggleState, bool updateStatus)
    {
        _isRecordingRegionSelectionArmed = false;
        _isRecordingRegionDragging = false;
        _selectedRecordingRegionRect = null;
        _recordingRegionPreviewRect = null;
        _recordingRegionContract = null;
        _recordingCaptureIntent = null;
        RecordingRegionOverlayCanvas.ReleasePointerCaptures();

        if (!keepToggleState)
        {
            _isSyncingProjectSettingsUi = true;
            try
            {
                PartialRecordingAreaToggle.IsOn = false;
            }
            finally
            {
                _isSyncingProjectSettingsUi = false;
            }
        }

        if (updateStatus)
            SetProjectSettingsStatus("Region selection cleared.");
    }

    private void ValidateRecordingRegionForSelectedTarget(bool showStatus)
    {
        if (_selectedCaptureItem is null)
        {
            if (_recordingCaptureIntent is not null || _recordingRegionContract is not null || _selectedRecordingRegionRect.HasValue)
                ClearRecordingRegionSelection(keepToggleState: true, updateStatus: false);

            if (showStatus && PartialRecordingAreaToggle.IsOn)
                SetProjectSettingsStatus("Pick a capture target before choosing a recording region.");

            return;
        }

        if (_recordingCaptureIntent is null && _recordingRegionContract is null)
            return;

        if (TryResolveRecordingRegionSelectionForCurrentTarget(
                _recordingCaptureIntent,
                _recordingRegionContract,
                out RecordingCaptureIntentContract? resolvedIntent,
                out RecordingRegionContract? resolvedRegion,
                out OutputRectF? resolvedNormalizedRegion,
                out bool selectionChanged,
                out string? failureMessage))
        {
            ApplyResolvedRecordingRegionSelection(resolvedIntent, resolvedRegion, resolvedNormalizedRegion);

            if (showStatus && selectionChanged)
            {
                SetProjectSettingsStatus("Region selection was refreshed for the current display. New region-mode recordings will capture only the selected area.");
            }

            return;
        }

        ClearRecordingRegionSelection(keepToggleState: true, updateStatus: false);
        if (showStatus && PartialRecordingAreaToggle.IsOn)
            SetProjectSettingsStatus(failureMessage ?? "Selected region was cleared because it no longer matches the chosen capture source.");
    }

    private ExportSettings BuildRecordingStartSettings(
        RecordingRegionContract? recordingRegion,
        RecordingCaptureIntentContract? recordingCaptureIntent)
    {
        ExportSettings settings = _preRecordingSettings.Clone();
        settings.CropRegion = new CropRegionSettings();

        if (recordingRegion is not null && recordingCaptureIntent is null)
            settings.CropRegion = recordingRegion.ToCropRegionSettings();

        return settings;
    }

    private RecordingRegionContract? BuildRecordingRegionForSessionStart()
    {
        if (!TryResolveRecordingRegionSelectionForCurrentTarget(
                _recordingCaptureIntent,
                _recordingRegionContract,
                out _,
                out RecordingRegionContract? resolvedRegion,
                out _,
                out _,
                out _))
        {
            return null;
        }

        return resolvedRegion;
    }

    private bool TryResolveRecordingRegionSelectionForCurrentTarget(
        RecordingCaptureIntentContract? captureIntent,
        RecordingRegionContract? legacyRegion,
        out RecordingCaptureIntentContract? resolvedIntent,
        out RecordingRegionContract? resolvedRegion,
        out OutputRectF? resolvedNormalizedRegion,
        out bool selectionChanged,
        out string? failureMessage)
    {
        resolvedIntent = null;
        resolvedRegion = null;
        resolvedNormalizedRegion = null;
        selectionChanged = false;
        failureMessage = null;

        if (_selectedCaptureItem is null)
        {
            failureMessage = "Pick a capture target before choosing a recording region.";
            return false;
        }

        if (!DisplayMonitorCatalog.TryResolveForCaptureItem(_selectedCaptureItem, out DisplayMonitorSnapshot currentDisplay))
        {
            failureMessage = "Could not resolve the selected display for region mode. Pick the display again and retry.";
            return false;
        }

        if (captureIntent is not null)
        {
            try
            {
                captureIntent.Validate();
            }
            catch (Exception ex)
            {
                failureMessage = $"Saved region data is invalid: {ex.Message}";
                return false;
            }

            if (!DisplayNamesReferToSameDisplay(captureIntent.TargetDisplayName, currentDisplay.FriendlyName, _selectedCaptureItem.DisplayName))
            {
                failureMessage = "The selected region belongs to a different display. Choose Region again for the current target.";
                return false;
            }

            try
            {
                RecordingRegionContract currentRegion = captureIntent.ToRecordingRegionContract(
                    _selectedCaptureItem.DisplayName,
                    _selectedCaptureItem.Size.Width,
                    _selectedCaptureItem.Size.Height);
                OutputRectF normalizedRegion = currentRegion.ToNormalizedRect();
                RecordingCaptureIntentContract currentIntent = BuildRecordingCaptureIntent(currentDisplay, normalizedRegion);

                selectionChanged =
                    captureIntent.TargetDisplayPixelWidth != currentDisplay.Width
                    || captureIntent.TargetDisplayPixelHeight != currentDisplay.Height
                    || captureIntent.TargetDisplayScalePercent != currentDisplay.ScalePercent
                    || captureIntent.TargetDisplayVirtualLeft != currentDisplay.Left
                    || captureIntent.TargetDisplayVirtualTop != currentDisplay.Top
                    || captureIntent.PixelLeft != currentIntent.PixelLeft
                    || captureIntent.PixelTop != currentIntent.PixelTop
                    || captureIntent.PixelWidth != currentIntent.PixelWidth
                    || captureIntent.PixelHeight != currentIntent.PixelHeight;

                resolvedIntent = currentIntent;
                resolvedRegion = currentRegion;
                resolvedNormalizedRegion = normalizedRegion;
                return true;
            }
            catch (Exception ex)
            {
                failureMessage = $"Could not restore the saved region for the current display: {ex.Message}";
                return false;
            }
        }

        if (legacyRegion is not null)
        {
            if (!legacyRegion.MatchesSource(
                    _selectedCaptureItem.DisplayName,
                    _selectedCaptureItem.Size.Width,
                    _selectedCaptureItem.Size.Height))
            {
                failureMessage = "The saved region no longer matches the current capture source. Choose Region again.";
                return false;
            }

            OutputRectF normalizedRegion = legacyRegion.ToNormalizedRect();
            resolvedIntent = BuildRecordingCaptureIntent(currentDisplay, normalizedRegion);
            resolvedRegion = legacyRegion.Clone();
            resolvedNormalizedRegion = normalizedRegion;
            selectionChanged = true;
            return true;
        }

        failureMessage = "Choose a recording region before starting recording.";
        return false;
    }

    private void ApplyResolvedRecordingRegionSelection(
        RecordingCaptureIntentContract? captureIntent,
        RecordingRegionContract? recordingRegion,
        OutputRectF? normalizedRegion)
    {
        _recordingCaptureIntent = captureIntent?.Clone();
        _recordingRegionContract = recordingRegion?.Clone();
        _selectedRecordingRegionRect = normalizedRegion;
        _recordingRegionPreviewRect = null;
        _isRecordingRegionDragging = false;
        _isRecordingRegionSelectionArmed = false;
    }

    private RecordingCaptureIntentContract BuildRecordingCaptureIntent(DisplayMonitorSnapshot targetDisplay, OutputRectF normalizedRegion)
    {
        Int32Rect region = ToDisplayRelativePixelRect(normalizedRegion, targetDisplay.Width, targetDisplay.Height);
        return new RecordingCaptureIntentContract
        {
            Mode = RecordingCaptureIntentContract.RegionMode,
            TargetDisplayName = targetDisplay.FriendlyName,
            TargetDisplayPixelWidth = targetDisplay.Width,
            TargetDisplayPixelHeight = targetDisplay.Height,
            TargetDisplayScalePercent = targetDisplay.ScalePercent,
            TargetDisplayVirtualLeft = targetDisplay.Left,
            TargetDisplayVirtualTop = targetDisplay.Top,
            PixelLeft = region.X,
            PixelTop = region.Y,
            PixelWidth = region.Width,
            PixelHeight = region.Height,
            NormalizedLeft = normalizedRegion.Left,
            NormalizedTop = normalizedRegion.Top,
            NormalizedWidth = normalizedRegion.Width,
            NormalizedHeight = normalizedRegion.Height,
        };
    }

    private static Int32Rect ToDisplayRelativePixelRect(OutputRectF normalizedRegion, int displayWidth, int displayHeight)
    {
        int left = Math.Clamp((int)Math.Round(normalizedRegion.Left * displayWidth), 0, displayWidth - 1);
        int top = Math.Clamp((int)Math.Round(normalizedRegion.Top * displayHeight), 0, displayHeight - 1);
        int right = Math.Clamp((int)Math.Round(normalizedRegion.Right * displayWidth), left + 1, displayWidth);
        int bottom = Math.Clamp((int)Math.Round(normalizedRegion.Bottom * displayHeight), top + 1, displayHeight);
        return NormalizeToEncoderSafeRect(left, top, right, bottom, displayWidth, displayHeight);
    }

    private static Int32Rect NormalizeToEncoderSafeRect(
        int left,
        int top,
        int right,
        int bottom,
        int displayWidth,
        int displayHeight)
    {
        if (((right - left) & 1) != 0)
        {
            if (right < displayWidth)
                right++;
            else if (left > 0)
                left--;
        }

        if (((bottom - top) & 1) != 0)
        {
            if (bottom < displayHeight)
                bottom++;
            else if (top > 0)
                top--;
        }

        return new Int32Rect(left, top, right - left, bottom - top);
    }

    private static bool DisplayNamesReferToSameDisplay(string? recordedDisplayName, string? currentFriendlyName, string? currentCaptureDisplayName)
    {
        if (string.IsNullOrWhiteSpace(recordedDisplayName))
            return false;

        return string.Equals(recordedDisplayName, currentFriendlyName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(recordedDisplayName, currentCaptureDisplayName, StringComparison.OrdinalIgnoreCase);
    }

    private bool TryGetPreviewSurfaceLayout(out PreviewSurfaceLayout layout)
    {
        layout = default;
        if (_selectedCaptureItem is null)
            return false;

        double hostWidth = PreviewSurfaceGrid.ActualWidth;
        double hostHeight = PreviewSurfaceGrid.ActualHeight;
        if (hostWidth <= 1
            || hostHeight <= 1
            || _selectedCaptureItem.Size.Width <= 0
            || _selectedCaptureItem.Size.Height <= 0)
        {
            return false;
        }

        double scale = Math.Min(
            hostWidth / _selectedCaptureItem.Size.Width,
            hostHeight / _selectedCaptureItem.Size.Height);
        double renderedWidth = _selectedCaptureItem.Size.Width * scale;
        double renderedHeight = _selectedCaptureItem.Size.Height * scale;
        double offsetX = (hostWidth - renderedWidth) / 2.0;
        double offsetY = (hostHeight - renderedHeight) / 2.0;
        layout = new PreviewSurfaceLayout(offsetX, offsetY, renderedWidth, renderedHeight);
        return true;
    }

    private OutputRectF NormalizeRecordingRegionRect(OutputRectF rect)
    {
        const double minimumSize = 0.05;

        double left = Math.Min(rect.Left, rect.Right);
        double top = Math.Min(rect.Top, rect.Bottom);
        double right = Math.Max(rect.Left, rect.Right);
        double bottom = Math.Max(rect.Top, rect.Bottom);

        left = Math.Clamp(left, 0, 1 - minimumSize);
        top = Math.Clamp(top, 0, 1 - minimumSize);
        right = Math.Clamp(right, left + minimumSize, 1);
        bottom = Math.Clamp(bottom, top + minimumSize, 1);

        return new OutputRectF((float)left, (float)top, (float)right, (float)bottom);
    }

    private void UpdateRecordingRegionOverlay()
    {
        if (!PartialRecordingAreaToggle.IsOn || PreviewImage.Visibility != Visibility.Visible)
        {
            RecordingRegionOverlayCanvas.Visibility = Visibility.Collapsed;
            RecordingRegionOverlayBorder.Visibility = Visibility.Collapsed;
            return;
        }

        if (!TryGetPreviewSurfaceLayout(out PreviewSurfaceLayout layout))
        {
            RecordingRegionOverlayCanvas.Visibility = Visibility.Collapsed;
            RecordingRegionOverlayBorder.Visibility = Visibility.Collapsed;
            return;
        }

        RecordingRegionOverlayCanvas.Width = PreviewSurfaceGrid.ActualWidth;
        RecordingRegionOverlayCanvas.Height = PreviewSurfaceGrid.ActualHeight;
        RecordingRegionOverlayCanvas.Visibility = Visibility.Visible;

        OutputRectF? rect = _isRecordingRegionDragging && _recordingRegionPreviewRect.HasValue
            ? _recordingRegionPreviewRect
            : _selectedRecordingRegionRect;

        if (!rect.HasValue)
        {
            RecordingRegionOverlayBorder.Visibility = Visibility.Collapsed;
            return;
        }

        double overlayLeft = layout.OffsetX + (rect.Value.Left * layout.Width);
        double overlayTop = layout.OffsetY + (rect.Value.Top * layout.Height);
        double overlayWidth = Math.Max(1, rect.Value.Width * layout.Width);
        double overlayHeight = Math.Max(1, rect.Value.Height * layout.Height);

        RecordingRegionOverlayBorder.Width = overlayWidth;
        RecordingRegionOverlayBorder.Height = overlayHeight;
        Canvas.SetLeft(RecordingRegionOverlayBorder, overlayLeft);
        Canvas.SetTop(RecordingRegionOverlayBorder, overlayTop);
        RecordingRegionOverlayBorder.Visibility = Visibility.Visible;
    }

    private RecordingRegionContract? CreateRecordingRegionContract(OutputRectF normalizedRect)
    {
        if (_selectedCaptureItem is null)
            return null;

        int sourceWidth = _selectedCaptureItem.Size.Width;
        int sourceHeight = _selectedCaptureItem.Size.Height;
        if (sourceWidth <= 0 || sourceHeight <= 0)
            return null;

        int left = Math.Clamp((int)Math.Round(normalizedRect.Left * sourceWidth), 0, sourceWidth - 1);
        int top = Math.Clamp((int)Math.Round(normalizedRect.Top * sourceHeight), 0, sourceHeight - 1);
        int right = Math.Clamp((int)Math.Round(normalizedRect.Right * sourceWidth), left + 1, sourceWidth);
        int bottom = Math.Clamp((int)Math.Round(normalizedRect.Bottom * sourceHeight), top + 1, sourceHeight);

        var contract = new RecordingRegionContract
        {
            SourceDisplayName = _selectedCaptureItem.DisplayName,
            SourceWidth = sourceWidth,
            SourceHeight = sourceHeight,
            Left = left,
            Top = top,
            Width = right - left,
            Height = bottom - top,
        };

        contract.Validate();
        return contract;
    }

    private void ApplyRecordingRegion(OutputRectF normalizedRect, bool updateStatus)
    {
        RecordingRegionContract? contract = CreateRecordingRegionContract(normalizedRect);
        if (contract is null)
            return;

        RecordingCaptureIntentContract? captureIntent = null;
        if (_selectedCaptureItem is not null
            && DisplayMonitorCatalog.TryResolveForCaptureItem(_selectedCaptureItem, out DisplayMonitorSnapshot targetDisplay))
        {
            captureIntent = BuildRecordingCaptureIntent(targetDisplay, contract.ToNormalizedRect());
        }

        ApplyResolvedRecordingRegionSelection(captureIntent, contract, contract.ToNormalizedRect());

        if (updateStatus)
            SetProjectSettingsStatus("Region selected. New region-mode recordings will capture only the selected area.");
    }

    private string BuildRecordingRegionStatusText()
    {
        if (!PartialRecordingAreaToggle.IsOn)
            return "Recording mode: full display.";

        if (_selectedCaptureItem is null)
            return "Region mode is on. Pick a capture target, then choose a region. New region-mode recordings will capture only the selected area.";

        if (_recordingRegionContract is not null)
        {
            return $"Region mode selected: {_recordingRegionContract.Left},{_recordingRegionContract.Top} - {_recordingRegionContract.Right},{_recordingRegionContract.Bottom} ({_recordingRegionContract.Width} x {_recordingRegionContract.Height}px). New region-mode recordings will capture only the selected area.";
        }

        return "Region mode is on. Choose Region before starting recording. New region-mode recordings will capture only the selected area.";
    }

    private void OnPreviewSurfaceSizeChanged(object sender, SizeChangedEventArgs e)
        => UpdateRecordingRegionOverlay();

    private void OnRecordingRegionOverlayPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!PartialRecordingAreaToggle.IsOn || !_isRecordingRegionSelectionArmed || _selectedCaptureItem is null)
            return;

        if (!TryGetPreviewSurfaceLayout(out PreviewSurfaceLayout layout))
            return;

        Point point = e.GetCurrentPoint(RecordingRegionOverlayCanvas).Position;
        if (point.X < layout.OffsetX
            || point.X > layout.OffsetX + layout.Width
            || point.Y < layout.OffsetY
            || point.Y > layout.OffsetY + layout.Height)
        {
            return;
        }

        _recordingRegionDragStartPoint = point;
        _isRecordingRegionDragging = true;
        _recordingRegionPreviewRect = null;
        RecordingRegionOverlayCanvas.CapturePointer(e.Pointer);
        UpdateRecordingRegionOverlay();
        e.Handled = true;
    }

    private void OnRecordingRegionOverlayPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isRecordingRegionDragging)
            return;

        if (!TryGetPreviewSurfaceLayout(out PreviewSurfaceLayout layout))
            return;

        Point point = e.GetCurrentPoint(RecordingRegionOverlayCanvas).Position;
        double startX = Math.Clamp((_recordingRegionDragStartPoint.X - layout.OffsetX) / layout.Width, 0, 1);
        double startY = Math.Clamp((_recordingRegionDragStartPoint.Y - layout.OffsetY) / layout.Height, 0, 1);
        double currentX = Math.Clamp((point.X - layout.OffsetX) / layout.Width, 0, 1);
        double currentY = Math.Clamp((point.Y - layout.OffsetY) / layout.Height, 0, 1);

        _recordingRegionPreviewRect = new OutputRectF(
            (float)Math.Min(startX, currentX),
            (float)Math.Min(startY, currentY),
            (float)Math.Max(startX, currentX),
            (float)Math.Max(startY, currentY));
        UpdateRecordingRegionOverlay();
        e.Handled = true;
    }

    private void OnRecordingRegionOverlayPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isRecordingRegionDragging)
            return;

        OutputRectF? previewRect = _recordingRegionPreviewRect;
        _isRecordingRegionDragging = false;
        _recordingRegionPreviewRect = null;
        RecordingRegionOverlayCanvas.ReleasePointerCaptures();

        if (!previewRect.HasValue)
        {
            UpdateRecordingRegionOverlay();
            return;
        }

        if (previewRect.Value.Width < 0.05f || previewRect.Value.Height < 0.05f)
        {
            SetProjectSettingsStatus("Selected area is too small. Drag a larger region.");
            UpdateRecordingRegionOverlay();
            e.Handled = true;
            return;
        }

        ApplyRecordingRegion(NormalizeRecordingRegionRect(previewRect.Value), updateStatus: true);
        RefreshRecordingRegionUi();
        e.Handled = true;
    }

    private void OnRecordingRegionOverlayPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (!_isRecordingRegionDragging)
            return;

        _isRecordingRegionDragging = false;
        _recordingRegionPreviewRect = null;
        RecordingRegionOverlayCanvas.ReleasePointerCaptures();
        UpdateRecordingRegionOverlay();
    }

    private void OnRecordingHotkeysToggled(object sender, RoutedEventArgs e)
    {
        if (_isSyncingHotkeySettingsUi)
            return;

        _globalHotkeySettings = new GlobalHotkeySettings
        {
            SchemaVersion = GlobalHotkeySettings.CurrentSchemaVersion,
            EnableRecordingHotkeys = RecordingHotkeysToggle.IsOn,
            EnableShowWindowHotkey = _globalHotkeySettings.EnableShowWindowHotkey,
        };

        SaveGlobalHotkeySettings();
        ApplyGlobalHotkeySettings();
    }

    private void OnShowWindowHotkeyToggled(object sender, RoutedEventArgs e)
    {
        if (_isSyncingHotkeySettingsUi)
            return;

        _globalHotkeySettings = new GlobalHotkeySettings
        {
            SchemaVersion = GlobalHotkeySettings.CurrentSchemaVersion,
            EnableRecordingHotkeys = _globalHotkeySettings.EnableRecordingHotkeys,
            EnableShowWindowHotkey = ShowWindowHotkeyToggle.IsOn,
        };

        SaveGlobalHotkeySettings();
        ApplyGlobalHotkeySettings();
    }

    private void InitializeSessionLibrary()
    {
        SessionLibraryList.ItemsSource = _sessionLibraryEntries;
        SessionLibraryRootText.Text = $"Sessions in {SessionStoragePaths.GetDefaultSessionRoot()}";
        _sessionLibraryUiState = _sessionLibraryUiStateStore.LoadOrDefault();
        UpdateSessionLibrarySelectionUi(null);
        RefreshPrimaryActionStates();
        _ = RefreshSessionLibraryAsync();
    }

    private async Task RefreshSessionLibraryAsync(string? preferredSelectionDir = null)
    {
        int refreshVersion = Interlocked.Increment(ref _sessionLibraryRefreshVersion);
        _isRefreshingSessionLibrary = true;
        SetSessionLibraryState("Scanning local sessions...");
        RefreshPrimaryActionStates();

        try
        {
            var entries = await Task.Run(() => _sessionLibraryDiscoveryService.Discover());
            if (refreshVersion != _sessionLibraryRefreshVersion)
                return;

            _isSyncingSessionLibrarySelection = true;
            try
            {
                _sessionLibraryEntries.Clear();
                foreach (SessionLibraryEntry entry in entries)
                    _sessionLibraryEntries.Add(entry);

                SessionLibraryEntry? selection = ResolveSessionLibrarySelection(entries, preferredSelectionDir);
                SessionLibraryList.SelectedItem = selection;
                _selectedSessionEntry = selection;
                if (selection is not null)
                {
                    _lastOutputDir = selection.SessionDir;
                    RememberLastOpenableSessionDirectory(selection.SessionDir, selection.CanOpen);
                    SaveSessionLibrarySelection(selection.SessionDir);
                }
                else
                {
                    SaveSessionLibrarySelection(null);
                }
            }
            finally
            {
                _isSyncingSessionLibrarySelection = false;
            }

            UpdateRecoveryNeededState(entries);
            UpdateSessionLibraryStateAfterRefresh(entries);
            UpdateSessionLibrarySelectionUi(_selectedSessionEntry);
            if (_selectedSessionEntry is not null)
                await EnsureSelectedSessionThumbnailAsync(_selectedSessionEntry);
        }
        catch (Exception ex)
        {
            if (refreshVersion != _sessionLibraryRefreshVersion)
                return;

            _isSyncingSessionLibrarySelection = true;
            try
            {
                _sessionLibraryEntries.Clear();
                SessionLibraryList.SelectedItem = null;
            }
            finally
            {
                _isSyncingSessionLibrarySelection = false;
            }

            UpdateRecoveryNeededState([]);
            UpdateSessionLibrarySelectionUi(null);
            SetSessionLibraryState($"Could not scan sessions: {ex.Message}");
        }
        finally
        {
            if (refreshVersion == _sessionLibraryRefreshVersion)
            {
                _isRefreshingSessionLibrary = false;
                RefreshPrimaryActionStates();
            }
        }
    }

    private SessionLibraryEntry? ResolveSessionLibrarySelection(
        IReadOnlyList<SessionLibraryEntry> entries,
        string? preferredSelectionDir)
    {
        if (!string.IsNullOrWhiteSpace(preferredSelectionDir))
        {
            SessionLibraryEntry? preferredMatch = entries.FirstOrDefault(entry =>
                string.Equals(entry.SessionDir, preferredSelectionDir, StringComparison.OrdinalIgnoreCase));
            if (preferredMatch is not null)
                return preferredMatch;
        }

        SessionLibraryEntry? interruptedMatch = entries.FirstOrDefault(entry => entry.IsInterrupted);
        if (interruptedMatch is not null)
            return interruptedMatch;

        return entries.FirstOrDefault(entry => entry.CanOpen) ?? entries.FirstOrDefault();
    }

    private void UpdateRecoveryNeededState(IReadOnlyList<SessionLibraryEntry> entries)
    {
        _interruptedSessionCount = entries.Count(entry => entry.IsInterrupted);
        string? message = _interruptedSessionCount > 0
            ? $"{BuildInterruptedSessionSummary(_interruptedSessionCount)} Review or discard it from the Session Library."
            : null;
        SetRecoveryBanner(message);
    }

    private void SetRecoveryBanner(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            SessionRecoveryBannerText.Text = string.Empty;
            SessionRecoveryBanner.Visibility = Visibility.Collapsed;
            return;
        }

        SessionRecoveryBannerText.Text = text;
        SessionRecoveryBanner.Visibility = Visibility.Visible;
    }

    private void UpdateSessionLibraryStateAfterRefresh(IReadOnlyList<SessionLibraryEntry> entries)
    {
        if (entries.Count == 0)
        {
            SetSessionLibraryState("No sessions found yet. Your next recording or imported video will appear here.");
            return;
        }

        int openableCount = entries.Count(entry => entry.CanOpen);
        int incompleteCount = entries.Count(entry => entry.Status == SessionLibraryEntryStatus.Incomplete);
        int corruptCount = entries.Count(entry => entry.Status == SessionLibraryEntryStatus.Corrupt);

        SetSessionLibraryState(
            $"{entries.Count} session(s) · {openableCount} ready · {incompleteCount} incomplete · {corruptCount} corrupt");
    }

    private void SetSessionLibraryState(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            SessionLibraryStateText.Text = string.Empty;
            SessionLibraryStateText.Visibility = Visibility.Collapsed;
            return;
        }

        SessionLibraryStateText.Text = text;
        SessionLibraryStateText.Visibility = Visibility.Visible;
    }

    private async void OnRefreshSessionLibrary(object sender, RoutedEventArgs e)
        => await RefreshSessionLibraryFromCurrentSelectionAsync();

    private Task RefreshSessionLibraryFromCurrentSelectionAsync()
        => RefreshSessionLibraryAsync(_selectedSessionEntry?.SessionDir);

    private async void OnImportVideo(object sender, RoutedEventArgs e)
        => await ImportVideoAsync();

    private async Task ImportVideoAsync()
    {
        try
        {
            var picker = new FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, _windowHandle);
            picker.SuggestedStartLocation = PickerLocationId.VideosLibrary;
            picker.FileTypeFilter.Add(".mp4");
            picker.FileTypeFilter.Add(".mov");
            picker.FileTypeFilter.Add(".mkv");
            picker.FileTypeFilter.Add(".avi");
            picker.FileTypeFilter.Add(".wmv");
            picker.FileTypeFilter.Add(".webm");
            picker.FileTypeFilter.Add(".m4v");

            StorageFile? file = await picker.PickSingleFileAsync();
            if (file is null)
                return;

            SetSessionLibraryState("Importing selected video...");
            RefreshPrimaryActionStates();

            SessionVideoImportResult result = await Task.Run(() => _sessionVideoImportService.ImportVideo(file.Path));
            await RefreshSessionLibraryAsync(result.SessionDirectory);

            _recordingStatusOverride = $"Imported video as session {Path.GetFileName(result.SessionDirectory)}.";
            RefreshWindowStatePresentation();

            if (_selectedSessionEntry?.CanOpen == true
                && string.Equals(_selectedSessionEntry.SessionDir, result.SessionDirectory, StringComparison.OrdinalIgnoreCase))
            {
                var exportWindow = new ExportWindow(result.SessionDirectory);
                exportWindow.Activate();
            }
        }
        catch (Exception ex)
        {
            await ShowErrorAsync("Video import failed", ex.Message);
            await RefreshSessionLibraryAsync(_selectedSessionEntry?.SessionDir);
        }
    }

    private async void OnImportPackage(object sender, RoutedEventArgs e)
        => await ImportPackageAsync();

    private async Task ImportPackageAsync()
    {
        try
        {
            var picker = new FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, _windowHandle);
            picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
            picker.FileTypeFilter.Add(SessionStoragePaths.SessionPackageFileExtension);
            picker.FileTypeFilter.Add(".zip");

            StorageFile? file = await picker.PickSingleFileAsync();
            if (file is null)
                return;

            SetSessionLibraryState("Importing selected package...");
            RefreshPrimaryActionStates();

            SessionPackageImportResult result = await Task.Run(() => _sessionPackageImportService.Import(file.Path));
            await RefreshSessionLibraryAsync(result.SessionDirectory);

            _recordingStatusOverride = $"Imported package as session {Path.GetFileName(result.SessionDirectory)}.";
            RefreshWindowStatePresentation();

            if (result.OmittedExternalAssets.Count > 0)
            {
                await ShowMessageAsync(
                    "Package imported with warnings",
                    $"The session imported successfully, but these machine-local export assets were not included in the package:\n\n{FormatOmittedExternalAssets(result.OmittedExternalAssets)}");
            }

            if (_selectedSessionEntry?.CanOpen == true
                && string.Equals(_selectedSessionEntry.SessionDir, result.SessionDirectory, StringComparison.OrdinalIgnoreCase))
            {
                var exportWindow = new ExportWindow(result.SessionDirectory);
                exportWindow.Activate();
            }
        }
        catch (Exception ex)
        {
            await ShowErrorAsync("Package import failed", ex.Message);
            await RefreshSessionLibraryAsync(_selectedSessionEntry?.SessionDir);
        }
    }

    private async void OnSessionLibrarySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingSessionLibrarySelection)
            return;

        _selectedSessionEntry = SessionLibraryList.SelectedItem as SessionLibraryEntry;
        if (_selectedSessionEntry is not null)
        {
            _lastOutputDir = _selectedSessionEntry.SessionDir;
            RememberLastOpenableSessionDirectory(_selectedSessionEntry.SessionDir, _selectedSessionEntry.CanOpen);
            SaveSessionLibrarySelection(_selectedSessionEntry.SessionDir);
        }
        else
        {
            SaveSessionLibrarySelection(null);
        }

        UpdateSessionLibrarySelectionUi(_selectedSessionEntry);
        RefreshPrimaryActionStates();

        if (_selectedSessionEntry is not null)
            await EnsureSelectedSessionThumbnailAsync(_selectedSessionEntry);
    }

    private void SaveSessionLibrarySelection(string? sessionDir)
    {
        _sessionLibraryUiState = new SessionLibraryUiState
        {
            SchemaVersion = SessionLibraryUiState.CurrentSchemaVersion,
            LastSelectedSessionDir = string.IsNullOrWhiteSpace(sessionDir) ? null : sessionDir,
        };

        try
        {
            _sessionLibraryUiStateStore.Save(_sessionLibraryUiState);
        }
        catch
        {
            // Local UI state should not block the main workflow.
        }
    }

    private void UpdateSessionLibrarySelectionUi(SessionLibraryEntry? entry)
    {
        _selectedSessionEntry = entry;

        if (entry is null)
        {
            SessionLibrarySelectionTitleText.Text = "No session selected";
            SessionLibrarySelectionSubtitleText.Text = "Select a session to reopen it, reveal its folder, or reuse its saved settings.";
            SessionLibrarySelectionStatusText.Text = "Select a session to inspect or reopen it.";
            SetSelectedSessionThumbnail(null, "No session preview available");
            RefreshPrimaryActionStates();
            return;
        }

        SessionLibrarySelectionTitleText.Text = entry.SessionId;
        SessionLibrarySelectionSubtitleText.Text = $"{entry.DisplayTimestamp} · {entry.DisplaySummary}";
        SessionLibrarySelectionStatusText.Text = $"{entry.DisplayStatus} · {entry.StatusDetail}";
        SetSelectedSessionThumbnail(entry.ThumbnailPath, entry.CanOpen ? "Generating preview…" : "No session preview available");
        RefreshPrimaryActionStates();
    }

    private async Task EnsureSelectedSessionThumbnailAsync(SessionLibraryEntry entry)
    {
        if (!entry.CanOpen)
        {
            SetSelectedSessionThumbnail(null, "No session preview available");
            return;
        }

        string? thumbnailPath = entry.ThumbnailPath;
        if (thumbnailPath is null)
            SetSelectedSessionThumbnail(null, "Generating preview…");

        thumbnailPath ??= await _sessionLibraryThumbnailProvider.EnsureThumbnailAsync(entry);
        if (!string.Equals(_selectedSessionEntry?.SessionDir, entry.SessionDir, StringComparison.OrdinalIgnoreCase))
            return;

        SetSelectedSessionThumbnail(thumbnailPath, thumbnailPath is null ? "Preview unavailable" : null);
    }

    private void SetSelectedSessionThumbnail(string? thumbnailPath, string? placeholderText)
    {
        if (!string.IsNullOrWhiteSpace(thumbnailPath) && File.Exists(thumbnailPath))
        {
            try
            {
                SessionLibraryThumbnailImage.Source = new BitmapImage(new Uri(thumbnailPath, UriKind.Absolute));
                SessionLibraryThumbnailImage.Visibility = Visibility.Visible;
                SessionLibraryThumbnailPlaceholder.Text = string.Empty;
                SessionLibraryThumbnailPlaceholder.Visibility = Visibility.Collapsed;
                return;
            }
            catch
            {
            }
        }

        SessionLibraryThumbnailImage.Source = null;
        SessionLibraryThumbnailImage.Visibility = Visibility.Collapsed;
        SessionLibraryThumbnailPlaceholder.Text = placeholderText ?? "No session preview available";
        SessionLibraryThumbnailPlaceholder.Visibility = Visibility.Visible;
    }

    private void RefreshPrimaryActionStates()
    {
        RecordingCommandState state = GetRecordingCommandState();
        bool isRecordingWorkflowActive = state is RecordingCommandState.Starting
            or RecordingCommandState.Recording
            or RecordingCommandState.Pausing
            or RecordingCommandState.Paused
            or RecordingCommandState.Resuming
            or RecordingCommandState.Stopping;
        string? preferredRevealDir = GetPreferredRevealDirectory();
        string? preferredOpenDir = GetPreferredOpenableSessionDirectory();
        bool canUseRecordToggle = CanStartRecordingFromShell(state) || CanStopRecordingFromShell(state);
        bool canPauseResume = CanPauseRecordingFromShell(state) || CanResumeRecordingFromShell(state);

        RecordToggle.Content = state is RecordingCommandState.Recording
            or RecordingCommandState.Pausing
            or RecordingCommandState.Paused
            or RecordingCommandState.Resuming
            or RecordingCommandState.Starting
            or RecordingCommandState.Stopping
            ? "⏹  Stop Recording"
            : "⏺  Start Recording";
        SetRecordToggleChecked(state is RecordingCommandState.Recording
            or RecordingCommandState.Pausing
            or RecordingCommandState.Paused
            or RecordingCommandState.Resuming
            or RecordingCommandState.Starting
            or RecordingCommandState.Stopping);
        RecordToggle.IsEnabled = canUseRecordToggle;
        PauseResumeButton.Content = CanResumeRecordingFromShell(state) ? "▶  Resume" : "⏸  Pause";
        PauseResumeButton.IsEnabled = canPauseResume;
        PickTargetButton.IsEnabled = !isRecordingWorkflowActive;
        PartialRecordingAreaToggle.IsEnabled = !isRecordingWorkflowActive;
        SelectRecordingAreaButton.IsEnabled = !isRecordingWorkflowActive
            && PartialRecordingAreaToggle.IsOn
            && _selectedCaptureItem is not null;
        ClearRecordingAreaButton.IsEnabled = !isRecordingWorkflowActive
            && PartialRecordingAreaToggle.IsOn
            && (_recordingCaptureIntent is not null
                || _recordingRegionContract is not null
                || _selectedRecordingRegionRect.HasValue);

        OpenFolderButton.IsEnabled = !isRecordingWorkflowActive
            && !string.IsNullOrWhiteSpace(preferredRevealDir)
            && Directory.Exists(preferredRevealDir);
        ExportButton.IsEnabled = !isRecordingWorkflowActive && !string.IsNullOrWhiteSpace(preferredOpenDir);
        ImportVideoButton.IsEnabled = !isRecordingWorkflowActive && !_isRefreshingSessionLibrary;
        ImportPackageButton.IsEnabled = !isRecordingWorkflowActive && !_isRefreshingSessionLibrary;
        RefreshLibraryButton.IsEnabled = !isRecordingWorkflowActive && !_isRefreshingSessionLibrary;
        OpenSelectedSessionButton.IsEnabled = !isRecordingWorkflowActive && _selectedSessionEntry?.CanOpen == true;
        RevealSelectedSessionButton.IsEnabled = !isRecordingWorkflowActive
            && _selectedSessionEntry is not null
            && Directory.Exists(_selectedSessionEntry.SessionDir);
        ReuseSelectedSessionSettingsButton.IsEnabled = !isRecordingWorkflowActive && _selectedSessionEntry?.HasReusableSettings == true;
        ExportSelectedSessionPackageButton.IsEnabled = !isRecordingWorkflowActive && _selectedSessionEntry?.CanOpen == true;
        DiscardSelectedSessionButton.IsEnabled = !isRecordingWorkflowActive && CanDiscardSelectedSession(_selectedSessionEntry);
        RefreshCommandPaletteIfOpen();
    }

    private string? GetPreferredRevealDirectory()
    {
        if (_selectedSessionEntry is not null && Directory.Exists(_selectedSessionEntry.SessionDir))
            return _selectedSessionEntry.SessionDir;

        if (!string.IsNullOrWhiteSpace(_lastOutputDir) && Directory.Exists(_lastOutputDir))
            return _lastOutputDir;

        string sessionRoot = SessionStoragePaths.GetDefaultSessionRoot();
        return Directory.Exists(sessionRoot) ? sessionRoot : null;
    }

    private string? GetPreferredOpenableSessionDirectory()
    {
        if (_selectedSessionEntry?.CanOpen == true)
            return _selectedSessionEntry.SessionDir;

        return SessionLibraryDiscoveryService.IsSessionDirectoryOpenable(_lastOpenableSessionDir)
            ? _lastOpenableSessionDir
            : null;
    }

    private void RememberLastOpenableSessionDirectory(string? sessionDir, bool? canOpen = null)
    {
        bool isOpenable = canOpen ?? SessionLibraryDiscoveryService.IsSessionDirectoryOpenable(sessionDir);
        if (isOpenable && !string.IsNullOrWhiteSpace(sessionDir))
            _lastOpenableSessionDir = sessionDir;
    }

    private void OnOpenSelectedSession(object sender, RoutedEventArgs e)
        => OpenSelectedSession();

    private void OpenSelectedSession()
    {
        if (_selectedSessionEntry?.CanOpen != true)
            return;

        OpenExportWindow(_selectedSessionEntry.SessionDir);
    }

    private void OnRevealSelectedSession(object sender, RoutedEventArgs e)
        => RevealSelectedSession();

    private void RevealSelectedSession()
    {
        if (_selectedSessionEntry is null || !Directory.Exists(_selectedSessionEntry.SessionDir))
            return;

        RevealDirectory(_selectedSessionEntry.SessionDir);
    }

    private async void OnExportSelectedSessionPackage(object sender, RoutedEventArgs e)
        => await ExportSelectedSessionPackageAsync();

    private async Task ExportSelectedSessionPackageAsync()
    {
        if (_selectedSessionEntry?.CanOpen != true)
            return;

        try
        {
            var picker = new FileSavePicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, _windowHandle);
            picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
            picker.SuggestedFileName = $"{_selectedSessionEntry.SessionId}{SessionStoragePaths.SessionPackageFileExtension}";
            picker.FileTypeChoices.Add("ScreenStudio Package", [SessionStoragePaths.SessionPackageFileExtension]);

            StorageFile? file = await picker.PickSaveFileAsync();
            if (file is null)
                return;

            SetSessionLibraryState("Exporting selected session package...");
            RefreshPrimaryActionStates();

            SessionPackageExportResult result = await Task.Run(() =>
                _sessionPackageExportService.Export(_selectedSessionEntry.SessionDir, file.Path));

            if (result.Manifest.OmittedExternalAssets.Count > 0)
            {
                await ShowMessageAsync(
                    "Package exported with warnings",
                    $"Created '{Path.GetFileName(result.PackagePath)}'.\n\nThese machine-local export assets were not included in the package:\n\n{FormatOmittedExternalAssets(result.Manifest.OmittedExternalAssets)}");
            }
            else
            {
                await ShowMessageAsync(
                    "Package exported",
                    $"Created '{Path.GetFileName(result.PackagePath)}'.");
            }
        }
        catch (Exception ex)
        {
            await ShowErrorAsync("Package export failed", ex.Message);
        }
        finally
        {
            await RefreshSessionLibraryAsync(_selectedSessionEntry?.SessionDir);
        }
    }

    private void OnReuseSelectedSessionSettings(object sender, RoutedEventArgs e)
        => ReuseSelectedSessionSettings();

    private void ReuseSelectedSessionSettings()
    {
        if (_selectedSessionEntry?.HasReusableSettings != true)
            return;

        try
        {
            var document = SessionProjectSettingsDocument.Load(SessionProjectSettingsDocument.GetPath(_selectedSessionEntry.SessionDir));
            _preRecordingSettings = document.InitialExportSettings.Clone();
            _preRecordingSettings.CropRegion = new CropRegionSettings();
            _selectedPreRecordingPresetId = null;

            string statusMessage = $"Reused settings from {_selectedSessionEntry.SessionId}.";
            if (document.RecordingCaptureIntent is not null
                && TryResolveRecordingRegionSelectionForCurrentTarget(
                    document.RecordingCaptureIntent,
                    document.RecordingRegion,
                    out RecordingCaptureIntentContract? resolvedIntent,
                    out RecordingRegionContract? resolvedRegion,
                    out OutputRectF? resolvedNormalizedRegion,
                    out bool selectionChanged,
                    out _))
            {
                _isSyncingProjectSettingsUi = true;
                try
                {
                    PartialRecordingAreaToggle.IsOn = true;
                }
                finally
                {
                    _isSyncingProjectSettingsUi = false;
                }

                ApplyResolvedRecordingRegionSelection(resolvedIntent, resolvedRegion, resolvedNormalizedRegion);
                statusMessage = selectionChanged
                    ? $"Reused settings from {_selectedSessionEntry.SessionId}. Region mode was restored using the current display geometry."
                    : $"Reused settings from {_selectedSessionEntry.SessionId}, including the saved region mode selection.";
            }
            else if (document.RecordingRegion is not null
                && _selectedCaptureItem is not null
                && document.RecordingRegion.MatchesSource(
                    _selectedCaptureItem.DisplayName,
                    _selectedCaptureItem.Size.Width,
                    _selectedCaptureItem.Size.Height)
                && DisplayMonitorCatalog.TryResolveForCaptureItem(_selectedCaptureItem, out DisplayMonitorSnapshot currentDisplay))
            {
                _isSyncingProjectSettingsUi = true;
                try
                {
                    PartialRecordingAreaToggle.IsOn = false;
                }
                finally
                {
                    _isSyncingProjectSettingsUi = false;
                }

                RecordingRegionContract restoredRegion = document.RecordingRegion.Clone();
                OutputRectF normalizedRegion = restoredRegion.ToNormalizedRect();
                RecordingCaptureIntentContract restoredIntent = BuildRecordingCaptureIntent(currentDisplay, normalizedRegion);
                ApplyResolvedRecordingRegionSelection(restoredIntent, restoredRegion, normalizedRegion);
                statusMessage = $"Reused settings from {_selectedSessionEntry.SessionId}, including the legacy recorded-area selection.";
            }
            else
            {
                _isSyncingProjectSettingsUi = true;
                try
                {
                    PartialRecordingAreaToggle.IsOn = false;
                }
                finally
                {
                    _isSyncingProjectSettingsUi = false;
                }

                ClearRecordingRegionSelection(keepToggleState: true, updateStatus: false);
                if (document.RecordingCaptureIntent is not null)
                {
                    statusMessage = $"Reused settings from {_selectedSessionEntry.SessionId}. Region mode was not restored because the saved display no longer matches the current capture target.";
                }
                else if (document.RecordingRegion is not null)
                {
                    statusMessage = $"Reused settings from {_selectedSessionEntry.SessionId}. Recorded-area selection was not restored because it does not match the current capture source.";
                }
            }

            SyncProjectSettingsControlsFromState();
            SavePreRecordingSettings();
            RefreshRecordingRegionUi();
            SetProjectSettingsStatus(statusMessage);
        }
        catch (Exception ex)
        {
            SetProjectSettingsStatus($"Could not reuse settings: {ex.Message}");
        }
    }

    private async void OnDiscardSelectedSession(object sender, RoutedEventArgs e)
        => await DiscardSelectedSessionAsync();

    private async Task DiscardSelectedSessionAsync()
    {
        if (!CanDiscardSelectedSession(_selectedSessionEntry))
            return;

        SessionLibraryEntry entry = _selectedSessionEntry!;
        var dialog = new ContentDialog
        {
            Title = "Discard interrupted session?",
            Content = $"Delete the interrupted session folder '{entry.SessionId}'? This only applies to interrupted sessions that cannot be opened.",
            PrimaryButtonText = "Discard",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot,
        };

        if (await dialog.ShowAsync() is not ContentDialogResult.Primary)
            return;

        try
        {
            Directory.Delete(entry.SessionDir, recursive: true);
            if (string.Equals(_lastOutputDir, entry.SessionDir, StringComparison.OrdinalIgnoreCase))
                _lastOutputDir = string.Empty;

            await RefreshSessionLibraryAsync();
            _recordingStatusOverride = $"Discarded interrupted session — {entry.SessionId}";
        }
        catch (Exception ex)
        {
            await ShowErrorAsync("Could not discard interrupted session", ex.Message);
        }
        finally
        {
            RefreshPrimaryActionStates();
            RefreshWindowStatePresentation();
        }
    }

    // ── Open output folder ────────────────────────────────────────────────────


    private void OnOpenFolder(object sender, RoutedEventArgs e)
        => OpenPreferredRevealDirectory();

    private void OpenPreferredRevealDirectory()
    {
        string? directory = GetPreferredRevealDirectory();
        if (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
            RevealDirectory(directory);
    }

    private void OnExport(object sender, RoutedEventArgs e)
        => OpenPreferredExportWindow();

    private void OpenPreferredExportWindow()
    {
        string? sessionDir = GetPreferredOpenableSessionDirectory();
        if (string.IsNullOrWhiteSpace(sessionDir))
            return;

        OpenExportWindow(sessionDir);
    }

    private void OpenExportWindow(string sessionDir)
    {
        var exportWindow = new ExportWindow(sessionDir);
        exportWindow.Activate();
    }

    private async Task ShowCommandPaletteAsync()
    {
        if (_commandPaletteDialog?.IsOpen == true)
        {
            _commandPaletteDialog.RefreshItems();
            return;
        }

        _commandPaletteDialog = new CommandPaletteDialog(
            "Quick Actions",
            BuildCommandPaletteItems);
        _commandPaletteDialog.Closed += OnCommandPaletteClosed;
        await _commandPaletteDialog.ShowPaletteAsync(RootGrid.XamlRoot);
    }

    private void OnCommandPaletteClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        if (_commandPaletteDialog is not null)
            _commandPaletteDialog.Closed -= OnCommandPaletteClosed;

        _commandPaletteDialog = null;
    }

    private void RefreshCommandPaletteIfOpen()
        => _commandPaletteDialog?.RefreshItems();

    private IReadOnlyList<CommandPaletteItem> BuildCommandPaletteItems()
    {
        RecordingCommandState state = GetRecordingCommandState();
        bool isRecordingWorkflowActive = state is RecordingCommandState.Starting
            or RecordingCommandState.Recording
            or RecordingCommandState.Stopping;
        string? preferredRevealDir = GetPreferredRevealDirectory();
        string? preferredOpenDir = GetPreferredOpenableSessionDirectory();
        SessionLibraryEntry? selectedSession = _selectedSessionEntry;

        return
        [
            new CommandPaletteItem
            {
                Id = "record.start",
                Title = "Start Recording",
                Subtitle = BuildCaptureTargetSummary(),
                Group = "Recording",
                Keywords = "record capture start hotkey",
                IsEnabled = CanStartRecordingFromShell(state),
                DisabledReason = BuildStartRecordingDisabledReason(state),
                ExecuteAsync = () => TryStartRecordingAsync(RecordingTrigger.UiButton),
            },
            new CommandPaletteItem
            {
                Id = "record.stop",
                Title = "Stop Recording",
                Subtitle = "Stop the active recording session.",
                Group = "Recording",
                Keywords = "record capture stop finalize",
                IsEnabled = CanStopRecordingFromShell(state),
                DisabledReason = BuildStopRecordingDisabledReason(state),
                ExecuteAsync = () => TryStopRecordingAsync(RecordingTrigger.UiButton),
            },
            new CommandPaletteItem
            {
                Id = "session.open-export",
                Title = "Open Export",
                Subtitle = preferredOpenDir is null
                    ? "Open the last valid session in the export window."
                    : $"Open {Path.GetFileName(preferredOpenDir)} in the export window.",
                Group = "Sessions",
                Keywords = "export open session selected",
                IsEnabled = !isRecordingWorkflowActive && !string.IsNullOrWhiteSpace(preferredOpenDir),
                DisabledReason = isRecordingWorkflowActive
                    ? "Wait for the recording workflow to finish."
                    : "No valid session is available to export.",
                ExecuteAsync = () =>
                {
                    OpenPreferredExportWindow();
                    return Task.CompletedTask;
                },
            },
            new CommandPaletteItem
            {
                Id = "session.open-selected",
                Title = "Open Selected Session",
                Subtitle = selectedSession?.SessionId is null
                    ? "Open the currently selected session."
                    : $"Open {selectedSession.SessionId}.",
                Group = "Sessions",
                Keywords = "open selected session library export",
                IsEnabled = !isRecordingWorkflowActive && selectedSession?.CanOpen == true,
                DisabledReason = BuildSelectedSessionOpenDisabledReason(isRecordingWorkflowActive, selectedSession),
                ExecuteAsync = () =>
                {
                    OpenSelectedSession();
                    return Task.CompletedTask;
                },
            },
            new CommandPaletteItem
            {
                Id = "session.reuse-settings",
                Title = "Reuse Selected Session Settings",
                Subtitle = "Copy the selected session's reusable export settings into the main window.",
                Group = "Sessions",
                Keywords = "reuse preset settings selected session",
                IsEnabled = !isRecordingWorkflowActive && selectedSession?.HasReusableSettings == true,
                DisabledReason = BuildReuseSettingsDisabledReason(isRecordingWorkflowActive, selectedSession),
                ExecuteAsync = () =>
                {
                    ReuseSelectedSessionSettings();
                    return Task.CompletedTask;
                },
            },
            new CommandPaletteItem
            {
                Id = "session.reveal-selected",
                Title = "Reveal Selected Session",
                Subtitle = "Open the selected session folder in Explorer.",
                Group = "Sessions",
                Keywords = "reveal selected session folder explorer",
                IsEnabled = !isRecordingWorkflowActive
                    && selectedSession is not null
                    && Directory.Exists(selectedSession.SessionDir),
                DisabledReason = isRecordingWorkflowActive
                    ? "Wait for the recording workflow to finish."
                    : selectedSession is null
                        ? "Select a session first."
                        : "The selected session folder is unavailable.",
                ExecuteAsync = () =>
                {
                    RevealSelectedSession();
                    return Task.CompletedTask;
                },
            },
            new CommandPaletteItem
            {
                Id = "session.package-export",
                Title = "Export Selected Session as Package",
                Subtitle = "Create a portable .sspkg archive from the selected session.",
                Group = "Import / Package",
                Keywords = "package export session sspkg portable",
                IsEnabled = !isRecordingWorkflowActive && selectedSession?.CanOpen == true,
                DisabledReason = BuildSelectedSessionOpenDisabledReason(isRecordingWorkflowActive, selectedSession),
                ExecuteAsync = ExportSelectedSessionPackageAsync,
            },
            new CommandPaletteItem
            {
                Id = "session.package-import",
                Title = "Import Package",
                Subtitle = "Import a portable .sspkg session package.",
                Group = "Import / Package",
                Keywords = "import package sspkg zip session",
                IsEnabled = !isRecordingWorkflowActive && !_isRefreshingSessionLibrary,
                DisabledReason = BuildLibraryMutationDisabledReason(isRecordingWorkflowActive),
                ExecuteAsync = ImportPackageAsync,
            },
            new CommandPaletteItem
            {
                Id = "session.video-import",
                Title = "Import Existing Video",
                Subtitle = "Create a bounded session from an existing video file.",
                Group = "Import / Package",
                Keywords = "import video mp4 mov mkv",
                IsEnabled = !isRecordingWorkflowActive && !_isRefreshingSessionLibrary,
                DisabledReason = BuildLibraryMutationDisabledReason(isRecordingWorkflowActive),
                ExecuteAsync = ImportVideoAsync,
            },
            new CommandPaletteItem
            {
                Id = "library.refresh",
                Title = "Refresh Session Library",
                Subtitle = "Rescan local sessions and refresh selection state.",
                Group = "Sessions",
                Keywords = "refresh session library rescan",
                IsEnabled = !isRecordingWorkflowActive && !_isRefreshingSessionLibrary,
                DisabledReason = BuildLibraryMutationDisabledReason(isRecordingWorkflowActive),
                ExecuteAsync = RefreshSessionLibraryFromCurrentSelectionAsync,
            },
            new CommandPaletteItem
            {
                Id = "session.discard-interrupted",
                Title = "Discard Interrupted Session",
                Subtitle = "Delete the selected interrupted session if it cannot be opened safely.",
                Group = "Sessions",
                Keywords = "discard interrupted delete broken session",
                IsEnabled = !isRecordingWorkflowActive && CanDiscardSelectedSession(selectedSession),
                DisabledReason = BuildDiscardSelectedSessionDisabledReason(isRecordingWorkflowActive, selectedSession),
                ExecuteAsync = DiscardSelectedSessionAsync,
            },
            new CommandPaletteItem
            {
                Id = "folder.open-output",
                Title = "Open Output Folder",
                Subtitle = preferredRevealDir is null
                    ? "Reveal the selected session or default session root."
                    : $"Reveal {Path.GetFileName(preferredRevealDir)} in Explorer.",
                Group = "Window / App",
                Keywords = "open output folder reveal explorer",
                IsEnabled = !isRecordingWorkflowActive
                    && !string.IsNullOrWhiteSpace(preferredRevealDir)
                    && Directory.Exists(preferredRevealDir),
                DisabledReason = isRecordingWorkflowActive
                    ? "Wait for the recording workflow to finish."
                    : "No output folder is available yet.",
                ExecuteAsync = () =>
                {
                    OpenPreferredRevealDirectory();
                    return Task.CompletedTask;
                },
            },
            new CommandPaletteItem
            {
                Id = "app.exit",
                Title = "Exit",
                Subtitle = "Close ScreenStudio.",
                Group = "Window / App",
                Keywords = "exit quit close app",
                IsEnabled = CanExitApplicationFromTray(state),
                DisabledReason = CanExitApplicationFromTray(state)
                    ? null
                    : "Exit is disabled while a recording is starting, active, or stopping.",
                ExecuteAsync = () =>
                {
                    TryExitApplication();
                    return Task.CompletedTask;
                },
            },
        ];
    }

    private string? BuildStartRecordingDisabledReason(RecordingCommandState state)
    {
        if (CanStartRecordingFromShell(state))
            return null;

        return state switch
        {
            RecordingCommandState.IdleUnarmed => "Select a capture target before starting recording.",
            RecordingCommandState.Starting => "Recording is already starting.",
            RecordingCommandState.Recording => "A recording is already in progress.",
            RecordingCommandState.Pausing => "Recording is already pausing.",
            RecordingCommandState.Paused => "Resume or stop the current recording before starting another one.",
            RecordingCommandState.Resuming => "Recording is already resuming.",
            RecordingCommandState.Stopping => "Wait for the current recording to finish stopping.",
            RecordingCommandState.Faulted => "Resolve the current recording fault before starting again.",
            _ => "Start recording is unavailable in the current state.",
        };
    }

    private static string? BuildStopRecordingDisabledReason(RecordingCommandState state)
        => CanStopRecordingFromShell(state)
            ? null
            : state switch
            {
                RecordingCommandState.Starting => "Wait for recording to start before stopping it.",
                RecordingCommandState.Pausing => "Wait for recording to finish pausing before stopping it.",
                RecordingCommandState.Resuming => "Wait for recording to finish resuming before stopping it.",
                RecordingCommandState.Stopping => "Recording is already stopping.",
                _ => "No active recording is running.",
            };

    private static string? BuildSelectedSessionOpenDisabledReason(bool isRecordingWorkflowActive, SessionLibraryEntry? selectedSession)
    {
        if (isRecordingWorkflowActive)
            return "Wait for the recording workflow to finish.";

        if (selectedSession is null)
            return "Select a session first.";

        return selectedSession.CanOpen
            ? null
            : selectedSession.StatusDetail;
    }

    private static string? BuildReuseSettingsDisabledReason(bool isRecordingWorkflowActive, SessionLibraryEntry? selectedSession)
    {
        if (isRecordingWorkflowActive)
            return "Wait for the recording workflow to finish.";

        if (selectedSession is null)
            return "Select a session first.";

        return selectedSession.HasReusableSettings
            ? null
            : "The selected session does not expose reusable settings.";
    }

    private static string? BuildDiscardSelectedSessionDisabledReason(bool isRecordingWorkflowActive, SessionLibraryEntry? selectedSession)
    {
        if (isRecordingWorkflowActive)
            return "Wait for the recording workflow to finish.";

        if (selectedSession is null)
            return "Select a session first.";

        if (!selectedSession.IsInterrupted)
            return "Only interrupted sessions can be discarded from here.";

        if (selectedSession.CanOpen)
            return "Openable sessions cannot be discarded with the interrupted-session action.";

        return "The selected session is not safe to discard.";
    }

    private string? BuildLibraryMutationDisabledReason(bool isRecordingWorkflowActive)
    {
        if (isRecordingWorkflowActive)
            return "Wait for the recording workflow to finish.";

        return _isRefreshingSessionLibrary
            ? "The session library is already refreshing."
            : null;
    }

    // ── Live preview ──────────────────────────────────────────────────────────

    private void OnPreviewFrameReady(byte[] pixels, int width, int height)
    {
        // Fire-and-forget dispatch to UI thread
        _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, async () =>
        {
            try
            {
                // Create a SoftwareBitmap from the raw BGRA byte array
                var bitmap = new SoftwareBitmap(
                    BitmapPixelFormat.Bgra8,
                    width,
                    height,
                    BitmapAlphaMode.Premultiplied);

                bitmap.CopyFromBuffer(pixels.AsBuffer());

                // SoftwareBitmapSource requires Bgra8 Premultiplied
                var source = new SoftwareBitmapSource();
                await source.SetBitmapAsync(bitmap);
                PreviewImage.Source = source;
                UpdateRecordingRegionOverlay();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MainWindow] Preview update failed: {ex.Message}");
            }
        });
    }

    // ── Status bar timer ────────────────────────────────────────────────────────

    private void OnStatusTick(object? sender, object e)
    {
        if (_session is null) return;

        int    frames = _session.FrameCount;
        var    dur    = _session.Duration;

        FrameCountText.Text = $"Frames: {frames:N0}";
        DurationText.Text   = $"{(int)dur.TotalHours:D2}:{dur.Minutes:D2}:{dur.Seconds:D2}";
    }

    private RecordingCommandState GetRecordingCommandState()
    {
        if (_isStartingRecording)
            return RecordingCommandState.Starting;

        if (_isPausingRecording)
            return RecordingCommandState.Pausing;

        if (_isResumingRecording)
            return RecordingCommandState.Resuming;

        if (_isStoppingRecording)
            return RecordingCommandState.Stopping;

        if (_session?.IsPaused == true)
            return RecordingCommandState.Paused;

        if (_session?.IsRecording == true)
            return RecordingCommandState.Recording;

        if (_hasRecordingFault)
            return RecordingCommandState.Faulted;

        return _selectedCaptureItem is not null && _session is not null
            ? RecordingCommandState.IdleArmed
            : RecordingCommandState.IdleUnarmed;
    }

    private bool CanStartRecordingFromShell(RecordingCommandState state)
        => state == RecordingCommandState.IdleArmed
            || (state == RecordingCommandState.Faulted
                && _selectedCaptureItem is not null
                && _session is not null);

    private static bool CanStopRecordingFromShell(RecordingCommandState state)
        => state is RecordingCommandState.Recording
            or RecordingCommandState.Paused;

    private static bool CanPauseRecordingFromShell(RecordingCommandState state)
        => state == RecordingCommandState.Recording;

    private static bool CanResumeRecordingFromShell(RecordingCommandState state)
        => state == RecordingCommandState.Paused;

    private static bool CanExitApplicationFromTray(RecordingCommandState state)
        => state is not RecordingCommandState.Starting
            and not RecordingCommandState.Recording
            and not RecordingCommandState.Pausing
            and not RecordingCommandState.Paused
            and not RecordingCommandState.Resuming
            and not RecordingCommandState.Stopping;

    private void RefreshWindowStatePresentation()
    {
        RecordingCommandState state = GetRecordingCommandState();

        Title = state switch
        {
            RecordingCommandState.IdleArmed => "ScreenStudio — Ready",
            RecordingCommandState.Starting => "ScreenStudio — Starting",
            RecordingCommandState.Recording => "ScreenStudio — Recording",
            RecordingCommandState.Pausing => "ScreenStudio — Pausing",
            RecordingCommandState.Paused => "ScreenStudio — Paused",
            RecordingCommandState.Resuming => "ScreenStudio — Resuming",
            RecordingCommandState.Stopping => "ScreenStudio — Finalizing",
            _ => "ScreenStudio — Capture",
        };

        StatusText.Text = BuildStatusText(state);
        QuickAccessStatusText.Text = BuildQuickAccessStatusText();
        RefreshSystemTrayState(state);
    }

    private void RefreshSystemTrayState(RecordingCommandState state)
    {
        _systemTrayController?.Update(BuildSystemTrayState(state));
    }

    private void DisposeSystemTray()
    {
        if (_systemTrayController is null)
            return;

        _systemTrayController.ShowRequested -= OnTrayShowRequested;
        _systemTrayController.StartRequested -= OnTrayStartRequested;
        _systemTrayController.PauseRequested -= OnTrayPauseRequested;
        _systemTrayController.ResumeRequested -= OnTrayResumeRequested;
        _systemTrayController.StopRequested -= OnTrayStopRequested;
        _systemTrayController.ExitRequested -= OnTrayExitRequested;
        _systemTrayController.Dispose();
        _systemTrayController = null;
    }

    private SystemTrayState BuildSystemTrayState(RecordingCommandState state)
    {
        bool canStop = CanStopRecordingFromShell(state);
        bool canStart = CanStartRecordingFromShell(state);
        bool canPause = CanPauseRecordingFromShell(state);
        bool canResume = CanResumeRecordingFromShell(state);

        string primaryActionLabel;
        SystemTrayPrimaryAction primaryAction;
        bool isPrimaryActionEnabled;

        if (canResume)
        {
            primaryActionLabel = "Resume Recording";
            primaryAction = SystemTrayPrimaryAction.ResumeRecording;
            isPrimaryActionEnabled = true;
        }
        else if (canPause)
        {
            primaryActionLabel = "Pause Recording";
            primaryAction = SystemTrayPrimaryAction.PauseRecording;
            isPrimaryActionEnabled = true;
        }
        else if (canStop)
        {
            primaryActionLabel = "Stop Recording";
            primaryAction = SystemTrayPrimaryAction.StopRecording;
            isPrimaryActionEnabled = true;
        }
        else
        {
            primaryActionLabel = "Start Recording";
            primaryAction = SystemTrayPrimaryAction.StartRecording;
            isPrimaryActionEnabled = canStart;
        }

        return new SystemTrayState(
            ToolTipText: BuildSystemTrayToolTipText(state),
            PrimaryActionLabel: primaryActionLabel,
            PrimaryAction: primaryAction,
            IsPrimaryActionEnabled: isPrimaryActionEnabled,
            CanExit: CanExitApplicationFromTray(state));
    }

    private string BuildSystemTrayToolTipText(RecordingCommandState state)
    {
        if (!string.IsNullOrWhiteSpace(_recordingStatusOverride)
            && state is not RecordingCommandState.Starting
            and not RecordingCommandState.Recording
            and not RecordingCommandState.Stopping)
        {
            return $"ScreenStudio: {_recordingStatusOverride}";
        }

        string? recoveryMessage = GetRecoveryNeededMessage();
        if (!string.IsNullOrWhiteSpace(recoveryMessage)
            && state is not RecordingCommandState.Starting
            and not RecordingCommandState.Recording
            and not RecordingCommandState.Stopping)
        {
            return $"ScreenStudio: {recoveryMessage}";
        }

        return state switch
        {
            RecordingCommandState.IdleUnarmed => "ScreenStudio: Select a capture target",
            RecordingCommandState.IdleArmed => "ScreenStudio: Ready to record",
            RecordingCommandState.Starting => "ScreenStudio: Starting recording",
            RecordingCommandState.Recording => "ScreenStudio: Recording",
            RecordingCommandState.Stopping => "ScreenStudio: Finalizing recording",
            RecordingCommandState.Faulted => "ScreenStudio: Recording error",
            _ => "ScreenStudio",
        };
    }

    private string BuildStatusText(RecordingCommandState state)
    {
        if (!string.IsNullOrWhiteSpace(_recordingStatusOverride)
            && state is not RecordingCommandState.Starting
            and not RecordingCommandState.Recording
            and not RecordingCommandState.Stopping)
        {
            return _recordingStatusOverride;
        }

        string? recoveryMessage = GetRecoveryNeededMessage();
        if (!string.IsNullOrWhiteSpace(recoveryMessage)
            && state is not RecordingCommandState.Starting
            and not RecordingCommandState.Recording
            and not RecordingCommandState.Stopping)
        {
            return $"Ready — {recoveryMessage}";
        }

        return state switch
        {
            RecordingCommandState.IdleUnarmed => "Ready — select a capture target before starting recording.",
            RecordingCommandState.IdleArmed => BuildIdleArmedStatusText(),
            RecordingCommandState.Starting => "Starting…",
            RecordingCommandState.Recording => BuildRecordingStatusText(),
            RecordingCommandState.Stopping => "Finalizing…",
            RecordingCommandState.Faulted => _recordingStatusOverride ?? $"Ready — {BuildCaptureTargetSummary()}",
            _ => "Ready",
        };
    }

    private string BuildIdleArmedStatusText()
    {
        string status = $"Ready — {BuildCaptureTargetSummary()}";
        if (ShouldAdvertiseHotkey(GlobalHotkeyAction.StartRecording))
            status += $" · Start: {GlobalHotkeyService.GetDisplayChord(GlobalHotkeyAction.StartRecording)}";

        return status;
    }

    private string BuildRecordingStatusText()
    {
        string status = "Recording…";
        if (ShouldAdvertiseHotkey(GlobalHotkeyAction.StopRecording))
            status += $" Stop: {GlobalHotkeyService.GetDisplayChord(GlobalHotkeyAction.StopRecording)}";

        return status;
    }

    private bool ShouldAdvertiseHotkey(GlobalHotkeyAction action)
    {
        bool isEnabledBySetting = action switch
        {
            GlobalHotkeyAction.StartRecording => _globalHotkeySettings.EnableRecordingHotkeys,
            GlobalHotkeyAction.StopRecording => _globalHotkeySettings.EnableRecordingHotkeys,
            GlobalHotkeyAction.ShowWindow => _globalHotkeySettings.EnableShowWindowHotkey,
            _ => false,
        };
        bool isRegisteredActive = (_globalHotkeyService?.GetRegistrationState(action)
            ?? GlobalHotkeyRegistrationState.RuntimeError) == GlobalHotkeyRegistrationState.Active;

        return GlobalHotkeyAdvertisementPolicy.CanAdvertise(isEnabledBySetting, isRegisteredActive);
    }

    private string BuildQuickAccessStatusText()
    {
        if (!string.IsNullOrWhiteSpace(_quickAccessStatusOverride))
            return _quickAccessStatusOverride;

        if (_globalHotkeyService is null)
            return "Global hotkeys unavailable.";

        List<string> active = [];
        List<string> unavailable = [];

        AppendHotkeyStatus(
            GlobalHotkeyAction.StartRecording,
            _globalHotkeySettings.EnableRecordingHotkeys,
            "Start",
            active,
            unavailable);
        AppendHotkeyStatus(
            GlobalHotkeyAction.StopRecording,
            _globalHotkeySettings.EnableRecordingHotkeys,
            "Stop",
            active,
            unavailable);
        AppendHotkeyStatus(
            GlobalHotkeyAction.ShowWindow,
            _globalHotkeySettings.EnableShowWindowHotkey,
            "Show ScreenStudio",
            active,
            unavailable);

        if (unavailable.Count > 0)
            return string.Join(" · ", unavailable);

        if (active.Count == 0)
            return "Global hotkeys disabled.";

        return $"Hotkeys active: {string.Join(", ", active)}";
    }

    private bool CanDiscardSelectedSession(SessionLibraryEntry? entry)
        => entry is not null
            && entry.IsInterrupted
            && !entry.CanOpen
            && Directory.Exists(entry.SessionDir)
            && IsUnderSessionRoot(entry.SessionDir);

    private bool IsUnderSessionRoot(string sessionDir)
    {
        string root = Path.GetFullPath(_sessionLibraryDiscoveryService.SessionRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        string candidate = Path.GetFullPath(sessionDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        return candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    private string? GetRecoveryNeededMessage()
        => _interruptedSessionCount > 0 ? BuildInterruptedSessionSummary(_interruptedSessionCount) : null;

    private static string BuildInterruptedSessionSummary(int count)
        => count == 1
            ? "1 interrupted session needs review."
            : $"{count} interrupted sessions need review.";

    private void AppendHotkeyStatus(
        GlobalHotkeyAction action,
        bool isEnabledBySetting,
        string label,
        List<string> active,
        List<string> unavailable)
    {
        if (!isEnabledBySetting)
            return;

        GlobalHotkeyRegistrationState state = _globalHotkeyService?.GetRegistrationState(action)
            ?? GlobalHotkeyRegistrationState.RuntimeError;

        switch (state)
        {
            case GlobalHotkeyRegistrationState.Active:
                active.Add($"{label} {GlobalHotkeyService.GetDisplayChord(action)}");
                break;

            case GlobalHotkeyRegistrationState.RegistrationConflict:
                unavailable.Add($"{label} hotkey unavailable (conflict)");
                break;

            case GlobalHotkeyRegistrationState.RuntimeError:
                unavailable.Add($"{label} hotkey unavailable");
                break;
        }
    }

    private string BuildCaptureTargetSummary()
    {
        if (_selectedCaptureItem is null)
            return "Capture";

        return $"{_selectedCaptureItem.DisplayName} ({_selectedCaptureItem.Size.Width}×{_selectedCaptureItem.Size.Height})";
    }

    private void EnsureStatusTimerRunning()
    {
        if (_statusTimer is not null)
        {
            if (!_statusTimer.IsEnabled)
                _statusTimer.Start();

            return;
        }

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _statusTimer.Tick += OnStatusTick;
        _statusTimer.Start();
    }

    private void StopStatusTimer()
    {
        if (_statusTimer is null)
            return;

        _statusTimer.Stop();
        _statusTimer.Tick -= OnStatusTick;
        _statusTimer = null;
    }

    private void SetRecordToggleChecked(bool isChecked)
    {
        bool current = RecordToggle.IsChecked == true;
        if (current == isChecked)
            return;

        _isUpdatingRecordToggle = true;
        try
        {
            RecordToggle.IsChecked = isChecked;
        }
        finally
        {
            _isUpdatingRecordToggle = false;
        }
    }

    internal void RestoreAndActivateFromShell()
        => RestoreAndActivateWindow();

    private void RestoreAndActivateWindow()
    {
        if (_windowHandle == nint.Zero)
            return;

        if (!HotkeyNativeMethods.IsWindowVisible(_windowHandle))
            HotkeyNativeMethods.ShowWindow(_windowHandle, HotkeyNativeMethods.SW_SHOW);

        if (HotkeyNativeMethods.IsIconic(_windowHandle))
            HotkeyNativeMethods.ShowWindow(_windowHandle, HotkeyNativeMethods.SW_RESTORE);

        Activate();
        HotkeyNativeMethods.SetForegroundWindow(_windowHandle);
    }

    private void HideToSystemTray()
    {
        if (_windowHandle != nint.Zero && HotkeyNativeMethods.IsWindowVisible(_windowHandle))
            HotkeyNativeMethods.ShowWindow(_windowHandle, HotkeyNativeMethods.SW_HIDE);
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowActualClose || _systemTrayController is null)
            return;

        args.Cancel = true;
        HideToSystemTray();
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    /// <summary>Returns the most recent session output directory path (best effort).</summary>
    private string GetOutputDir()
    {
        string root = SessionStoragePaths.GetDefaultSessionRoot();

        if (!Directory.Exists(root)) return root;

        // Return the most recently created sub-folder
        return Directory.GetDirectories(root)
            .OrderByDescending(d => Directory.GetCreationTime(d))
            .FirstOrDefault() ?? root;
    }

    private static void RevealDirectory(string directory)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{directory}\"",
            UseShellExecute = true,
        });
    }

    private async Task ShowErrorAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title             = title,
            Content           = message,
            CloseButtonText   = "OK",
            XamlRoot          = Content.XamlRoot,
        };
        await dialog.ShowAsync();
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = "OK",
            XamlRoot = Content.XamlRoot,
        };
        await dialog.ShowAsync();
    }

    private static string FormatOmittedExternalAssets(IReadOnlyList<SessionPackageOmittedAsset> assets)
        => string.Join(
            Environment.NewLine,
            assets.Select(asset => $"- {asset.SettingName}: {asset.OriginalPath}"));

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        StopStatusTimer();
        AppWindow.Closing -= OnAppWindowClosing;

        if (_globalHotkeyService is not null)
        {
            _globalHotkeyService.HotkeyPressed -= OnGlobalHotkeyPressed;
            _globalHotkeyService.RegistrationStatesChanged -= OnHotkeyRegistrationStatesChanged;
            _globalHotkeyService.Dispose();
            _globalHotkeyService = null;
        }

        DisposeSystemTray();

        _session?.Dispose();
        _session = null;
        _windowIcon?.Dispose();
        _windowIcon = null;
        Closed -= OnWindowClosed;
    }
}
