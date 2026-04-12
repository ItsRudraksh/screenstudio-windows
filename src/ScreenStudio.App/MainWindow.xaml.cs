using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using ScreenStudio.Core.Capture;
using ScreenStudio.Core.Session;
using Windows.Graphics.Capture;
using Windows.Graphics.Imaging;
using Windows.Storage;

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
    private RecordingSession? _session;
    private DispatcherTimer? _statusTimer;
    private string _lastOutputDir = string.Empty;
    private IReadOnlyList<CameraDeviceInfo>? _availableCameras;
    private GraphicsCaptureItem? _selectedCaptureItem;
    private string? _initializedWebcamDeviceId;

    // UI thread dispatcher (used from non-UI threads to update controls)
    private readonly DispatcherQueue _dispatcher;

    public MainWindow()
    {
        InitializeComponent();

        _dispatcher = DispatcherQueue.GetForCurrentThread();

        // Expand window to a comfortable default size
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1100, 720));
        Title = "ScreenStudio — Capture";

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
            await InitializeRecordingSessionAsync(item);

            // Enable record button
            RecordToggle.IsEnabled = true;
            StatusText.Text = $"Ready — {item.DisplayName} ({item.Size.Width}×{item.Size.Height})";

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
        if (_selectedCaptureItem is not null
            && !string.Equals(GetSelectedCameraId(), _initializedWebcamDeviceId, StringComparison.Ordinal))
        {
            await InitializeRecordingSessionAsync(_selectedCaptureItem);
        }

        if (_session is null) return;

        // Disable controls during async startup (webcam pipeline warm-up takes ~50–200ms)
        RecordToggle.IsEnabled     = false;
        PickTargetButton.IsEnabled = false;
        OpenFolderButton.IsEnabled = false;
        StatusText.Text            = "Starting…";

        try
        {
            await _session.StartRecordingAsync();

            RecordToggle.Content   = "⏹  Stop Recording";
            RecordToggle.IsEnabled = true;
            StatusText.Text        = "Recording…";
            if (GetSelectedCameraId() != null)
                WebcamStatusText.Text = "📷 Camera recording";

            // Start status polling timer
            _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _statusTimer.Tick += OnStatusTick;
            _statusTimer.Start();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MainWindow] StartRecording failed: {ex}");
            StatusText.Text            = $"Error: {ex.Message}";
            RecordToggle.IsChecked     = false;
            RecordToggle.IsEnabled     = true;
            PickTargetButton.IsEnabled = true;
        }
    }


    private async void OnRecordStop(object sender, RoutedEventArgs e)
    {
        if (_session is null) return;

        _statusTimer?.Stop();
        RecordToggle.Content       = "⏺  Start Recording";
        RecordToggle.IsEnabled     = false;
        PickTargetButton.IsEnabled = false;
        StatusText.Text            = "Finalizing…";

        try
        {
            await _session.StopRecordingAsync();

            // Capture the output dir before disposing
            _lastOutputDir = GetOutputDir();

            StatusText.Text            = $"Saved — {_lastOutputDir}";
            WebcamStatusText.Text      = WebcamToggle.IsOn ? "Select a camera above" : "";
            PickTargetButton.IsEnabled = true;
            RecordToggle.IsEnabled     = true;
            OpenFolderButton.IsEnabled = true;
            ExportButton.IsEnabled     = true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MainWindow] StopRecording failed: {ex}");
            StatusText.Text            = $"Error during finalization: {ex.Message}";
            PickTargetButton.IsEnabled = true;
        }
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

    // ── Open output folder ────────────────────────────────────────────────────


    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_lastOutputDir) && Directory.Exists(_lastOutputDir))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName        = "explorer.exe",
                Arguments       = $"\"{_lastOutputDir}\"",
                UseShellExecute = true
            });
        }
    }

    private void OnExport(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_lastOutputDir)) return;
        var exportWindow = new ExportWindow(_lastOutputDir);
        exportWindow.Activate();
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

    // ── Helpers ────────────────────────────────────────────────────────────────

    /// <summary>Returns the most recent session output directory path (best effort).</summary>
    private string GetOutputDir()
    {
        // The output dir is the session folder inside ~/Videos/ScreenStudio
        string root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "ScreenStudio");

        if (!Directory.Exists(root)) return root;

        // Return the most recently created sub-folder
        return Directory.GetDirectories(root)
            .OrderByDescending(d => Directory.GetCreationTime(d))
            .FirstOrDefault() ?? root;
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
}
