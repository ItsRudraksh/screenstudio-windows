using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media.Imaging;
using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.Presets;
using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Pickers;

namespace ScreenStudio.App;

/// <summary>
/// Export window: settings + preview + export progress.
/// </summary>
public sealed partial class ExportWindow : Window
{
    private readonly string _sessionDir;
    private readonly ExportPresetStore _presetStore;
    private readonly DispatcherTimer _previewPlaybackTimer;
    private readonly Stopwatch _previewPlaybackClock = new();
    private readonly object _previewPlaybackSessionGate = new();
    private RecordingSessionData? _sessionData;
    private CancellationTokenSource? _cts;
    private PreviewPlaybackSession? _previewPlaybackSession;
    private ExportSettings? _previewPlaybackSettingsSnapshot;
    private ExportSettings _currentSettings = new();
    private IReadOnlyList<ExportPresetSummary> _presetSummaries = Array.Empty<ExportPresetSummary>();
    private bool _isExporting;
    private bool _isPreviewPlaying;
    private bool _previewPlaybackRenderInFlight;
    private bool _ready;  // true once InitializeComponent has fully run
    private bool _timelineUiUpdating;
    private bool _isSyncingPresetUi;
    private bool _isSyncingSettingsUi;
    private bool _isReusablePresetDirty;
    private double? _pendingPlaybackEditedMs;
    private double _playbackStartEditedMs;
    private long _previewStateVersion;
    private string? _selectedReusablePresetId;
    private string? _sessionLoadError;

    public ExportWindow(string sessionDir)
    {
        _sessionDir = sessionDir;
        _presetStore = ExportPresetStore.CreateDefault();

        InitializeComponent();
        _ready = true;  // all named controls are now instantiated

        AppWindow.Resize(new Windows.Graphics.SizeInt32(1000, 680));
        Title = "ScreenStudio — Export";
        _previewPlaybackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _previewPlaybackTimer.Tick += OnPreviewPlaybackTick;
        Closed += OnWindowClosed;

        // Load session metadata to detect webcam availability and show PiP section
        try
        {
            _sessionData = SessionLoader.Load(_sessionDir);
            if (_sessionData.WebcamVideoPath != null && _sessionData.Metadata.WebcamCaptured)
            {
                WebcamPipSection.Visibility = Visibility.Visible;
            }

            RefreshTimelineUi();
            RefreshAudioUi();
        }
        catch (Exception ex)
        {
            _sessionLoadError = ex.Message;
            PreviewPlaceholder.Text = $"Session load failed: {ex.Message}";
            ExportStatusText.Text = $"Session load failed: {ex.Message}";
            ExportBtn.IsEnabled = false;
        }

        CaptureSettingsFromControls(trackPresetDirty: false);
        RefreshDisplayState();
        LoadReusablePresets();

        if (_sessionLoadError is null)
        {
            _ = GeneratePreviewAsync();
        }
    }

    // ── Settings change handlers ──────────────────────────────────────────────

    private void OnSettingChanged(object sender, object e)
    {
        if (!_ready || _isSyncingSettingsUi)
            return;

        MaybeResetPlatformPreset(sender);
        CaptureSettingsFromControls(trackPresetDirty: true);
        RefreshDisplayState();

        bool shouldRefreshPreview = ShouldRefreshPreviewForSettingChange(sender);
        if (_isPreviewPlaying || shouldRefreshPreview)
        {
            PausePreviewPlayback();
            InvalidatePreviewPlaybackSession();
        }

        if (shouldRefreshPreview)
            _ = GeneratePreviewAsync(PlayheadSlider.Value * 1000.0);
    }

    private void OnPlatformPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _isSyncingPresetUi || _isSyncingSettingsUi)
            return;

        ApplySelectedPlatformPreset();
        if (_selectedReusablePresetId is not null)
            _isReusablePresetDirty = true;

        RefreshDisplayState();
        PausePreviewPlayback();
        InvalidatePreviewPlaybackSession();
        _ = GeneratePreviewAsync(PlayheadSlider.Value * 1000.0);
    }

    private void OnReusablePresetSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _isSyncingPresetUi)
            return;

        if (ReusablePresetCombo.SelectedItem is not ExportPresetSummary summary)
            return;

        try
        {
            ApplyReusablePresetDocument(_presetStore.Load(summary.PresetId), $"Loaded preset \"{summary.Name}\".");
            PausePreviewPlayback();
            InvalidatePreviewPlaybackSession();
            _ = GeneratePreviewAsync(PlayheadSlider.Value * 1000.0);
        }
        catch (Exception ex)
        {
            SetReusablePresetStatus($"Preset load failed: {ex.Message}");
            LoadReusablePresets();
        }
    }

    private void OnPlayheadValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_ready || _timelineUiUpdating)
            return;

        PlayheadValueText.Text = $"Playhead: {PlayheadSlider.Value:F2}s";
    }

    private async void OnPlayheadCommit(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (!_ready || _timelineUiUpdating || _sessionData is null)
            return;

        PrepareForManualPreview(PlayheadSlider.Value * 1000.0);
        await GeneratePreviewAsync(PlayheadSlider.Value * 1000.0);
    }

    private void OnSelectionChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_timelineUiUpdating)
            return;

        double durationSeconds = GetEditedDurationSeconds();
        if (sender == SelectionStartBox)
            SelectionStartBox.Value = ClampSeconds(SelectionStartBox.Value, durationSeconds);
        else
            SelectionEndBox.Value = ClampSeconds(SelectionEndBox.Value, durationSeconds);
    }

    private async void OnResetFocusRegionClick(object sender, RoutedEventArgs e)
    {
        if (!_ready)
            return;

        _isSyncingSettingsUi = true;
        try
        {
            FocusRegionToggle.IsOn = false;
            FocusRegionLeftSlider.Value = 20;
            FocusRegionTopSlider.Value = 20;
            FocusRegionWidthSlider.Value = 60;
            FocusRegionHeightSlider.Value = 60;
            FocusRegionDimSlider.Value = 50;
        }
        finally
        {
            _isSyncingSettingsUi = false;
        }

        CaptureSettingsFromControls(trackPresetDirty: true);
        RefreshDisplayState();
        PausePreviewPlayback();
        InvalidatePreviewPlaybackSession();
        await GeneratePreviewAsync(PlayheadSlider.Value * 1000.0);
    }

    private async void OnResetContentMaskClick(object sender, RoutedEventArgs e)
    {
        if (!_ready)
            return;

        _isSyncingSettingsUi = true;
        try
        {
            ContentMaskToggle.IsOn = false;
            ContentMaskLeftSlider.Value = 20;
            ContentMaskTopSlider.Value = 20;
            ContentMaskWidthSlider.Value = 60;
            ContentMaskHeightSlider.Value = 60;
            ContentMaskOpacitySlider.Value = 100;
        }
        finally
        {
            _isSyncingSettingsUi = false;
        }

        CaptureSettingsFromControls(trackPresetDirty: true);
        RefreshDisplayState();
        PausePreviewPlayback();
        InvalidatePreviewPlaybackSession();
        await GeneratePreviewAsync(PlayheadSlider.Value * 1000.0);
    }

    private void OnPlayPauseClick(object sender, RoutedEventArgs e)
    {
        if (_isPreviewPlaying)
        {
            PausePreviewPlayback();
            return;
        }

        StartPreviewPlayback();
    }

    private async void OnPreviewHereClick(object sender, RoutedEventArgs e)
    {
        PrepareForManualPreview(PlayheadSlider.Value * 1000.0);
        await GeneratePreviewAsync(PlayheadSlider.Value * 1000.0);
    }

    private async void OnTrimStartClick(object sender, RoutedEventArgs e)
        => await ApplyTimelineEditAsync(doc => doc.TrimStart(PlayheadSlider.Value * 1000.0));

    private async void OnTrimEndClick(object sender, RoutedEventArgs e)
        => await ApplyTimelineEditAsync(doc => doc.TrimEnd(PlayheadSlider.Value * 1000.0));

    private async void OnCutSelectionClick(object sender, RoutedEventArgs e)
        => await ApplyTimelineEditAsync(doc => doc.CutSelection(GetSelectionStartMs(), GetSelectionEndMs()));

    private async void OnSpeedHalfClick(object sender, RoutedEventArgs e)
        => await ApplyTimelineEditAsync(doc => doc.ApplySpeed(GetSelectionStartMs(), GetSelectionEndMs(), 0.5));

    private async void OnSpeedNormalClick(object sender, RoutedEventArgs e)
        => await ApplyTimelineEditAsync(doc => doc.ApplySpeed(GetSelectionStartMs(), GetSelectionEndMs(), 1.0));

    private async void OnSpeedDoubleClick(object sender, RoutedEventArgs e)
        => await ApplyTimelineEditAsync(doc => doc.ApplySpeed(GetSelectionStartMs(), GetSelectionEndMs(), 2.0));

    private async void OnResetEditsClick(object sender, RoutedEventArgs e)
        => await ApplyTimelineEditAsync(doc => doc.Reset());

    private async void OnSaveReusablePresetClick(object sender, RoutedEventArgs e)
    {
        try
        {
            string? name = await PromptForPresetNameAsync();
            if (name is null)
                return;

            var created = _presetStore.Create(name, BuildSettings());
            ApplyReusablePresetDocument(created, $"Saved preset \"{created.Name}\".");
        }
        catch (Exception ex)
        {
            SetReusablePresetStatus($"Preset save failed: {ex.Message}");
        }
    }

    private void OnUpdateReusablePresetClick(object sender, RoutedEventArgs e)
    {
        if (_selectedReusablePresetId is null)
            return;

        try
        {
            var updated = _presetStore.Update(_selectedReusablePresetId, BuildSettings());
            ApplyReusablePresetDocument(updated, $"Updated preset \"{updated.Name}\".");
        }
        catch (Exception ex)
        {
            SetReusablePresetStatus($"Preset update failed: {ex.Message}");
        }
    }

    private async void OnDeleteReusablePresetClick(object sender, RoutedEventArgs e)
    {
        if (_selectedReusablePresetId is null)
            return;

        ExportPresetSummary? selectedSummary = _presetSummaries
            .FirstOrDefault(p => string.Equals(p.PresetId, _selectedReusablePresetId, StringComparison.Ordinal));
        string presetName = selectedSummary?.Name ?? _selectedReusablePresetId;

        bool confirmed = await ConfirmDeleteReusablePresetAsync(presetName);
        if (!confirmed)
            return;

        try
        {
            _presetStore.Delete(_selectedReusablePresetId);
            _selectedReusablePresetId = null;
            _isReusablePresetDirty = false;
            LoadReusablePresets();
            SetReusablePresetStatus($"Deleted preset \"{presetName}\".");
        }
        catch (Exception ex)
        {
            SetReusablePresetStatus($"Preset delete failed: {ex.Message}");
        }
    }

    private async void OnImportReusablePresetClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializePicker(picker);
        picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
        picker.FileTypeFilter.Add(".json");

        var file = await picker.PickSingleFileAsync();
        if (file is null)
            return;

        try
        {
            var imported = _presetStore.ImportFromFile(file.Path);
            ApplyReusablePresetDocument(imported, $"Imported preset \"{imported.Name}\".");
            _ = GeneratePreviewAsync(PlayheadSlider.Value * 1000.0);
        }
        catch (Exception ex)
        {
            SetReusablePresetStatus($"Preset import failed: {ex.Message}");
        }
    }

    private async void OnExportReusablePresetClick(object sender, RoutedEventArgs e)
    {
        if (_selectedReusablePresetId is null)
            return;

        ExportPresetSummary? selectedSummary = _presetSummaries
            .FirstOrDefault(p => string.Equals(p.PresetId, _selectedReusablePresetId, StringComparison.Ordinal));

        var picker = new FileSavePicker();
        InitializePicker(picker);
        picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
        picker.SuggestedFileName = SanitizeFileName(selectedSummary?.Name ?? "screenstudio-preset");
        picker.FileTypeChoices.Add("Preset JSON", new List<string> { ".json" });

        var file = await picker.PickSaveFileAsync();
        if (file is null)
            return;

        try
        {
            var exported = _presetStore.ExportToFile(_selectedReusablePresetId, file.Path);
            SetReusablePresetStatus($"Exported preset \"{exported.Name}\".");
        }
        catch (Exception ex)
        {
            SetReusablePresetStatus($"Preset export failed: {ex.Message}");
        }
    }

    private void OnOpenPresetFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_presetStore.PresetDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{_presetStore.PresetDirectory}\"",
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            SetReusablePresetStatus($"Could not open preset folder: {ex.Message}");
        }
    }

    // ── Preview generation ────────────────────────────────────────────────────

    private async Task GeneratePreviewAsync(double? editedMs = null)
    {
        long stateVersion = Interlocked.Read(ref _previewStateVersion);

        try
        {
            if (_sessionData is null)
                return;

            var settings = BuildSettings();
            double targetEditedMs = ClampEditedMs(
                editedMs ?? PlayheadSlider.Value * 1000.0,
                GetEditedDurationMs());

            PreviewFrameResult result = await Task.Run(() =>
                PreviewFrameRenderer.Render(_sessionData, settings, targetEditedMs));

            if (stateVersion != Interlocked.Read(ref _previewStateVersion))
                return;

            await ApplyPreviewFrameAsync(result);
        }
        catch (Exception ex)
        {
            if (stateVersion != Interlocked.Read(ref _previewStateVersion))
                return;

            PreviewPlaceholder.Text = $"Preview unavailable: {ex.Message}";
            PreviewPlaceholder.Visibility = Visibility.Visible;
        }
    }

    // ── Export ────────────────────────────────────────────────────────────────

    private async void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (_isExporting)
            return;

        // Pick output path via file save dialog
        var savePicker = new FileSavePicker();
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        WinRT.Interop.InitializeWithWindow.Initialize(savePicker, hwnd);

        bool isGif = FormatCombo.SelectedIndex == 1;
        savePicker.SuggestedStartLocation = PickerLocationId.VideosLibrary;
        savePicker.SuggestedFileName = "screenstudio_export";

        if (isGif)
        {
            savePicker.FileTypeChoices.Add("Animated GIF", new List<string> { ".gif" });
        }
        else
        {
            savePicker.FileTypeChoices.Add("MP4 Video", new List<string> { ".mp4" });
        }

        var file = await savePicker.PickSaveFileAsync();
        if (file is null)
            return;

        _isExporting = true;
        _cts = new CancellationTokenSource();

        ExportBtn.IsEnabled = false;
        CancelButton.IsEnabled = true;
        ExportProgress.Value = 0;
        ExportStatusText.Text = "Exporting...";

        try
        {
            var settings = BuildSettings();
            var pipeline = new ExportPipeline();

            var progress = new Progress<double>(p =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    ExportProgress.Value = p;
                    ExportStatusText.Text = $"Exporting... {p * 100:F0}%";
                });
            });

            await pipeline.ExportAsync(
                _sessionDir, file.Path, settings, progress, _cts.Token);

            ExportStatusText.Text = $"Exported to: {file.Path}";
            ExportProgress.Value = 1;
        }
        catch (OperationCanceledException)
        {
            ExportStatusText.Text = "Export cancelled.";
            ExportProgress.Value = 0;
        }
        catch (Exception ex)
        {
            ExportStatusText.Text = $"Export failed: {ex.Message}";
        }
        finally
        {
            _isExporting = false;
            ExportBtn.IsEnabled = true;
            CancelButton.IsEnabled = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private ExportSettings BuildSettings()
    {
        CaptureSettingsFromControls(trackPresetDirty: false);
        return _currentSettings.Clone();
    }

    private void CaptureSettingsFromControls(bool trackPresetDirty)
    {
        NormalizeFocusRegionControls();
        NormalizeContentMaskControls();

        _currentSettings.Padding = (int)PaddingSlider.Value;
        _currentSettings.CornerRadius = (float)CornerRadiusSlider.Value;
        _currentSettings.ZoomEnabled = ZoomToggle.IsOn;
        _currentSettings.ZoomLevel = (float)ZoomLevelSlider.Value;
        _currentSettings.FocusRegion ??= new FocusRegionSettings();
        _currentSettings.FocusRegion.Enabled = FocusRegionToggle.IsOn;
        _currentSettings.FocusRegion.Left = (float)(FocusRegionLeftSlider.Value / 100.0);
        _currentSettings.FocusRegion.Top = (float)(FocusRegionTopSlider.Value / 100.0);
        _currentSettings.FocusRegion.Width = (float)(FocusRegionWidthSlider.Value / 100.0);
        _currentSettings.FocusRegion.Height = (float)(FocusRegionHeightSlider.Value / 100.0);
        _currentSettings.FocusRegion.OutsideDimOpacity = (float)(FocusRegionDimSlider.Value / 100.0);
        _currentSettings.ContentMask ??= new ContentMaskSettings();
        _currentSettings.ContentMask.Enabled = ContentMaskToggle.IsOn;
        _currentSettings.ContentMask.Left = (float)(ContentMaskLeftSlider.Value / 100.0);
        _currentSettings.ContentMask.Top = (float)(ContentMaskTopSlider.Value / 100.0);
        _currentSettings.ContentMask.Width = (float)(ContentMaskWidthSlider.Value / 100.0);
        _currentSettings.ContentMask.Height = (float)(ContentMaskHeightSlider.Value / 100.0);
        _currentSettings.ContentMask.Opacity = (float)(ContentMaskOpacitySlider.Value / 100.0);
        _currentSettings.ClickIndicatorEnabled = ClickIndicatorToggle.IsOn;
        _currentSettings.CursorIdleHideEnabled = CursorIdleHideToggle.IsOn;
        _currentSettings.MotionBlurEnabled = MotionBlurToggle.IsOn;
        _currentSettings.MotionBlurIntensity = (float)MotionBlurIntensitySlider.Value;
        _currentSettings.KeyboardHudEnabled = KeyboardHudToggle.IsOn;
        _currentSettings.KeyboardHudDurationMs = (int)KeyboardHudDurationSlider.Value;
        _currentSettings.WebcamPipEnabled = WebcamPipSection.Visibility == Visibility.Visible
            ? WebcamPipToggle.IsOn
            : _currentSettings.WebcamPipEnabled;
        _currentSettings.WebcamReactivePipEnabled = WebcamPipSection.Visibility == Visibility.Visible
            ? WebcamReactiveToggle.IsOn
            : _currentSettings.WebcamReactivePipEnabled;
        _currentSettings.WebcamShape = WebcamShapeCombo.SelectedIndex == 0 ? WebcamShape.Circle : WebcamShape.RoundedRect;
        _currentSettings.WebcamPosition = (WebcamPosition)WebcamPositionCombo.SelectedIndex;
        _currentSettings.WebcamSizePercent = (float)(WebcamSizeSlider.Value / 100.0);
        _currentSettings.SystemAudioEnabled = SystemAudioToggle.IsEnabled
            ? SystemAudioToggle.IsOn
            : _currentSettings.SystemAudioEnabled;
        _currentSettings.MicrophoneAudioEnabled = MicrophoneAudioToggle.IsEnabled
            ? MicrophoneAudioToggle.IsOn
            : _currentSettings.MicrophoneAudioEnabled;
        _currentSettings.SystemAudioGain = SystemAudioGainSlider.IsEnabled
            ? (float)(SystemAudioGainSlider.Value / 100.0)
            : _currentSettings.SystemAudioGain;
        _currentSettings.MicrophoneAudioGain = MicrophoneAudioGainSlider.IsEnabled
            ? (float)(MicrophoneAudioGainSlider.Value / 100.0)
            : _currentSettings.MicrophoneAudioGain;
        _currentSettings.AudioPolishMode = (AudioPolishMode)AudioPolishCombo.SelectedIndex;
        _currentSettings.OutputLayoutPreset = (OutputLayoutPreset)LayoutCombo.SelectedIndex;
        _currentSettings.OutputBitrateMbps = (int)BitrateSlider.Value;
        _currentSettings.OutputFormat = FormatCombo.SelectedIndex == 1 ? ExportFormat.Gif : ExportFormat.Mp4;
        _currentSettings.Gif = new GifExportSettings
        {
            Fps = (int)GifFpsSlider.Value,
            MaxWidth = (int)GifWidthSlider.Value,
            DitherMode = GifDitherMode.Bayer,
            LoopForever = true,
        };

        var platformPreset = (PlatformExportPreset)PlatformPresetCombo.SelectedIndex;
        if (platformPreset != PlatformExportPreset.Custom)
        {
            var defaults = PlatformExportPresetResolver.Resolve(platformPreset);
            _currentSettings.PlatformExportPreset = platformPreset;
            _currentSettings.OutputLayoutPreset = defaults.LayoutPreset;
            _currentSettings.OutputWidth = defaults.OutputWidth;
            _currentSettings.OutputHeight = defaults.OutputHeight;
            _currentSettings.OutputFps = defaults.OutputFps;
            _currentSettings.OutputBitrateMbps = defaults.OutputBitrateMbps;
            _currentSettings.OutputFormat = defaults.OutputFormat;
        }
        else
        {
            _currentSettings.PlatformExportPreset = PlatformExportPreset.Custom;
        }

        if (trackPresetDirty && _selectedReusablePresetId is not null)
            _isReusablePresetDirty = true;

        UpdateReusablePresetUiState();
    }

    private void SyncControlsFromCurrentSettings()
    {
        _isSyncingPresetUi = true;
        _isSyncingSettingsUi = true;
        try
        {
            PaddingSlider.Value = _currentSettings.Padding;
            CornerRadiusSlider.Value = _currentSettings.CornerRadius;
            ZoomToggle.IsOn = _currentSettings.ZoomEnabled;
            ZoomLevelSlider.Value = _currentSettings.ZoomLevel;
            _currentSettings.FocusRegion ??= new FocusRegionSettings();
            _currentSettings.ContentMask ??= new ContentMaskSettings();
            FocusRegionToggle.IsOn = _currentSettings.FocusRegion.Enabled;
            FocusRegionLeftSlider.Value = Math.Clamp(_currentSettings.FocusRegion.Left * 100.0, FocusRegionLeftSlider.Minimum, FocusRegionLeftSlider.Maximum);
            FocusRegionTopSlider.Value = Math.Clamp(_currentSettings.FocusRegion.Top * 100.0, FocusRegionTopSlider.Minimum, FocusRegionTopSlider.Maximum);
            FocusRegionWidthSlider.Value = Math.Clamp(_currentSettings.FocusRegion.Width * 100.0, FocusRegionWidthSlider.Minimum, FocusRegionWidthSlider.Maximum);
            FocusRegionHeightSlider.Value = Math.Clamp(_currentSettings.FocusRegion.Height * 100.0, FocusRegionHeightSlider.Minimum, FocusRegionHeightSlider.Maximum);
            FocusRegionDimSlider.Value = Math.Clamp(_currentSettings.FocusRegion.OutsideDimOpacity * 100.0, FocusRegionDimSlider.Minimum, FocusRegionDimSlider.Maximum);
            ContentMaskToggle.IsOn = _currentSettings.ContentMask.Enabled;
            ContentMaskLeftSlider.Value = Math.Clamp(_currentSettings.ContentMask.Left * 100.0, ContentMaskLeftSlider.Minimum, ContentMaskLeftSlider.Maximum);
            ContentMaskTopSlider.Value = Math.Clamp(_currentSettings.ContentMask.Top * 100.0, ContentMaskTopSlider.Minimum, ContentMaskTopSlider.Maximum);
            ContentMaskWidthSlider.Value = Math.Clamp(_currentSettings.ContentMask.Width * 100.0, ContentMaskWidthSlider.Minimum, ContentMaskWidthSlider.Maximum);
            ContentMaskHeightSlider.Value = Math.Clamp(_currentSettings.ContentMask.Height * 100.0, ContentMaskHeightSlider.Minimum, ContentMaskHeightSlider.Maximum);
            ContentMaskOpacitySlider.Value = Math.Clamp(_currentSettings.ContentMask.Opacity * 100.0, ContentMaskOpacitySlider.Minimum, ContentMaskOpacitySlider.Maximum);
            ClickIndicatorToggle.IsOn = _currentSettings.ClickIndicatorEnabled;
            CursorIdleHideToggle.IsOn = _currentSettings.CursorIdleHideEnabled;
            MotionBlurToggle.IsOn = _currentSettings.MotionBlurEnabled;
            MotionBlurIntensitySlider.Value = _currentSettings.MotionBlurIntensity;
            KeyboardHudToggle.IsOn = _currentSettings.KeyboardHudEnabled;
            KeyboardHudDurationSlider.Value = _currentSettings.KeyboardHudDurationMs;
            WebcamPipToggle.IsOn = _currentSettings.WebcamPipEnabled;
            WebcamReactiveToggle.IsOn = _currentSettings.WebcamReactivePipEnabled;
            WebcamShapeCombo.SelectedIndex = _currentSettings.WebcamShape == WebcamShape.Circle ? 0 : 1;
            WebcamPositionCombo.SelectedIndex = (int)_currentSettings.WebcamPosition;
            WebcamSizeSlider.Value = Math.Clamp(_currentSettings.WebcamSizePercent * 100.0, WebcamSizeSlider.Minimum, WebcamSizeSlider.Maximum);
            PlatformPresetCombo.SelectedIndex = (int)_currentSettings.PlatformExportPreset;
            LayoutCombo.SelectedIndex = (int)_currentSettings.OutputLayoutPreset;
            FormatCombo.SelectedIndex = _currentSettings.OutputFormat == ExportFormat.Gif ? 1 : 0;
            GifFpsSlider.Value = Math.Clamp(_currentSettings.Gif?.Fps ?? 12, GifFpsSlider.Minimum, GifFpsSlider.Maximum);
            GifWidthSlider.Value = Math.Clamp(_currentSettings.Gif?.MaxWidth ?? 640, GifWidthSlider.Minimum, GifWidthSlider.Maximum);
            BitrateSlider.Value = Math.Clamp(_currentSettings.OutputBitrateMbps, BitrateSlider.Minimum, BitrateSlider.Maximum);
            SystemAudioToggle.IsOn = _currentSettings.SystemAudioEnabled;
            MicrophoneAudioToggle.IsOn = _currentSettings.MicrophoneAudioEnabled;
            SystemAudioGainSlider.Value = Math.Clamp(_currentSettings.SystemAudioGain * 100.0, SystemAudioGainSlider.Minimum, SystemAudioGainSlider.Maximum);
            MicrophoneAudioGainSlider.Value = Math.Clamp(_currentSettings.MicrophoneAudioGain * 100.0, MicrophoneAudioGainSlider.Minimum, MicrophoneAudioGainSlider.Maximum);
            AudioPolishCombo.SelectedIndex = (int)_currentSettings.AudioPolishMode;
        }
        finally
        {
            _isSyncingSettingsUi = false;
            _isSyncingPresetUi = false;
        }

        RefreshAudioUi();
        RefreshDisplayState();
    }

    private async Task ApplyTimelineEditAsync(Func<TimelineEditDocument, TimelineEditDocument> edit)
    {
        if (_sessionData is null)
            return;

        try
        {
            PausePreviewPlayback();
            TimelineEditDocument updated = edit(_sessionData.TimelineEdits);
            updated.Save(_sessionDir);
            _sessionData.TimelineEdits = updated;
            InvalidatePreviewPlaybackSession();
            RefreshTimelineUi();
            await GeneratePreviewAsync(PlayheadSlider.Value * 1000.0);
            ExportStatusText.Text = "Edits saved.";
        }
        catch (Exception ex)
        {
            ExportStatusText.Text = $"Edit failed: {ex.Message}";
        }
    }

    private void RefreshTimelineUi()
    {
        if (_sessionData is null)
            return;

        var timeline = TimelineValidator.Compile(_sessionData.TimelineEdits);
        _timelineUiUpdating = true;
        try
        {
            double durationSeconds = timeline.EditedDurationMs / 1000.0;
            TimelineSummaryText.Text = $"Edited duration: {durationSeconds:F2}s across {timeline.Segments.Count} segment(s)";

            PlayheadSlider.Maximum = Math.Max(durationSeconds, 0.01);
            PlayheadSlider.Value = ClampSeconds(PlayheadSlider.Value, durationSeconds);
            PlayheadValueText.Text = $"Playhead: {PlayheadSlider.Value:F2}s";

            SelectionStartBox.Maximum = durationSeconds;
            SelectionEndBox.Maximum = durationSeconds;
            SelectionStartBox.Value = ClampSeconds(SelectionStartBox.Value, durationSeconds);
            SelectionEndBox.Value = ClampSeconds(
                SelectionEndBox.Value <= 0 ? durationSeconds : SelectionEndBox.Value,
                durationSeconds);
        }
        finally
        {
            _timelineUiUpdating = false;
        }
    }

    private void OnPreviewPlaybackTick(object? sender, object e)
    {
        if (!_isPreviewPlaying || _sessionData is null)
            return;

        double durationMs = GetEditedDurationMs();
        if (durationMs <= 0)
        {
            PausePreviewPlayback();
            return;
        }

        double requestedEditedMs = ClampEditedMs(
            _playbackStartEditedMs + _previewPlaybackClock.Elapsed.TotalMilliseconds,
            durationMs);

        SetPlayheadSeconds(requestedEditedMs / 1000.0);
        RequestPlaybackFrame(requestedEditedMs);

        if (requestedEditedMs >= durationMs)
            PausePreviewPlayback();
    }

    private double GetSelectionStartMs() => SelectionStartBox.Value * 1000.0;

    private double GetSelectionEndMs() => SelectionEndBox.Value * 1000.0;

    private double GetEditedDurationSeconds()
    {
        if (_sessionData is null)
            return 0;

        return TimelineValidator.Compile(_sessionData.TimelineEdits).EditedDurationMs / 1000.0;
    }

    private static double ClampSeconds(double seconds, double durationSeconds)
        => Math.Min(durationSeconds, Math.Max(0, seconds));

    private double GetEditedDurationMs()
    {
        if (_sessionData is null)
            return 0;

        return TimelineValidator.Compile(_sessionData.TimelineEdits).EditedDurationMs;
    }

    private void StartPreviewPlayback()
    {
        if (_sessionData is null)
            return;

        double durationMs = GetEditedDurationMs();
        if (durationMs <= 0)
            return;

        CaptureSettingsFromControls(trackPresetDirty: false);

        double startEditedMs = ClampEditedMs(PlayheadSlider.Value * 1000.0, durationMs);
        if (startEditedMs >= durationMs)
        {
            startEditedMs = 0;
            SetPlayheadSeconds(0);
            InvalidatePreviewPlaybackSession();
        }
        else if (RequiresPreviewPlaybackReset(startEditedMs))
        {
            InvalidatePreviewPlaybackSession();
        }

        _previewPlaybackSettingsSnapshot = _currentSettings.Clone();
        _playbackStartEditedMs = startEditedMs;
        _pendingPlaybackEditedMs = null;
        _previewPlaybackClock.Restart();
        _previewPlaybackTimer.Start();
        _isPreviewPlaying = true;
        UpdatePlaybackUiState();
        RequestPlaybackFrame(startEditedMs);
    }

    private void PausePreviewPlayback()
    {
        if (!_isPreviewPlaying && !_previewPlaybackTimer.IsEnabled)
            return;

        _previewPlaybackTimer.Stop();
        _previewPlaybackClock.Reset();
        _pendingPlaybackEditedMs = null;
        _isPreviewPlaying = false;
        UpdatePlaybackUiState();
    }

    private void UpdatePlaybackUiState()
        => PlayPauseButton.Content = _isPreviewPlaying ? "Pause" : "Play";

    private void PrepareForManualPreview(double targetEditedMs)
    {
        PausePreviewPlayback();
        InvalidatePreviewPlaybackSession();
    }

    private bool RequiresPreviewPlaybackReset(double requestedEditedMs)
    {
        lock (_previewPlaybackSessionGate)
        {
            return RequiresBackwardPlaybackReset(
                _previewPlaybackSession?.LastRenderedEditedMs,
                requestedEditedMs);
        }
    }

    private void RequestPlaybackFrame(double editedMs)
    {
        _pendingPlaybackEditedMs = editedMs;
        if (_previewPlaybackRenderInFlight)
            return;

        _ = ProcessPlaybackPreviewAsync();
    }

    private async Task ProcessPlaybackPreviewAsync()
    {
        if (_previewPlaybackRenderInFlight)
            return;

        _previewPlaybackRenderInFlight = true;
        try
        {
            while (_pendingPlaybackEditedMs.HasValue)
            {
                double targetEditedMs = _pendingPlaybackEditedMs.Value;
                _pendingPlaybackEditedMs = null;
                long stateVersion = Interlocked.Read(ref _previewStateVersion);

                if (_sessionData is null)
                    return;

                PreviewFrameResult result = await Task.Run(() =>
                    RenderPlaybackFrame(_sessionData, targetEditedMs, stateVersion));

                if (stateVersion != Interlocked.Read(ref _previewStateVersion))
                    continue;

                await ApplyPreviewFrameAsync(result);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            PausePreviewPlayback();
            PreviewPlaceholder.Text = $"Preview unavailable: {ex.Message}";
            PreviewPlaceholder.Visibility = Visibility.Visible;
        }
        finally
        {
            _previewPlaybackRenderInFlight = false;
            if (_pendingPlaybackEditedMs.HasValue)
                _ = ProcessPlaybackPreviewAsync();
        }
    }

    private PreviewFrameResult RenderPlaybackFrame(
        RecordingSessionData sessionData,
        double targetEditedMs,
        long expectedStateVersion)
    {
        lock (_previewPlaybackSessionGate)
        {
            if (expectedStateVersion != Interlocked.Read(ref _previewStateVersion))
                throw new OperationCanceledException();

            PreviewPlaybackSession? playbackSession = _previewPlaybackSession;
            if (playbackSession is null
                || RequiresBackwardPlaybackReset(
                    playbackSession.LastRenderedEditedMs,
                    targetEditedMs))
            {
                playbackSession?.Dispose();
                playbackSession = new PreviewPlaybackSession(
                    sessionData,
                    (_previewPlaybackSettingsSnapshot ?? _currentSettings).Clone());
                _previewPlaybackSession = playbackSession;
            }

            return playbackSession.Render(targetEditedMs);
        }
    }

    private void InvalidatePreviewPlaybackSession()
    {
        lock (_previewPlaybackSessionGate)
        {
            _previewPlaybackSession?.Dispose();
            _previewPlaybackSession = null;
            _previewPlaybackSettingsSnapshot = null;
        }

        _pendingPlaybackEditedMs = null;
        Interlocked.Increment(ref _previewStateVersion);
    }

    private async Task ApplyPreviewFrameAsync(PreviewFrameResult result)
    {
        using var bitmap = new SoftwareBitmap(
            BitmapPixelFormat.Bgra8,
            result.Width,
            result.Height,
            BitmapAlphaMode.Premultiplied);
        bitmap.CopyFromBuffer(result.Pixels.AsBuffer());

        var source = new SoftwareBitmapSource();
        await source.SetBitmapAsync(bitmap);

        PreviewImage.Source = source;
        PreviewImage.Visibility = Visibility.Visible;
        PreviewPlaceholder.Visibility = Visibility.Collapsed;
    }

    private void SetPlayheadSeconds(double seconds)
    {
        _timelineUiUpdating = true;
        try
        {
            PlayheadSlider.Value = ClampSeconds(seconds, PlayheadSlider.Maximum);
            PlayheadValueText.Text = $"Playhead: {PlayheadSlider.Value:F2}s";
        }
        finally
        {
            _timelineUiUpdating = false;
        }
    }

    private void RefreshAudioUi()
    {
        bool hasSystemAudio = _sessionData?.SystemAudioPath is not null;
        bool hasMicAudio = _sessionData?.MicAudioPath is not null;

        bool previousSyncState = _isSyncingSettingsUi;
        _isSyncingSettingsUi = true;
        try
        {
            SystemAudioToggle.IsEnabled = hasSystemAudio;
            SystemAudioToggle.IsOn = hasSystemAudio ? SystemAudioToggle.IsOn : false;
            SystemAudioLabel.Text = hasSystemAudio ? "System Audio" : "System Audio (not recorded)";
            SystemAudioGainSlider.IsEnabled = hasSystemAudio;

            MicrophoneAudioToggle.IsEnabled = hasMicAudio;
            MicrophoneAudioToggle.IsOn = hasMicAudio ? MicrophoneAudioToggle.IsOn : false;
            MicrophoneAudioLabel.Text = hasMicAudio ? "Microphone" : "Microphone (not recorded)";
            MicrophoneAudioGainSlider.IsEnabled = hasMicAudio;
        }
        finally
        {
            _isSyncingSettingsUi = previousSyncState;
        }
    }

    private void ApplySelectedPlatformPreset()
    {
        var preset = (PlatformExportPreset)PlatformPresetCombo.SelectedIndex;
        if (preset == PlatformExportPreset.Custom)
        {
            _currentSettings.PlatformExportPreset = PlatformExportPreset.Custom;
            return;
        }

        var defaults = PlatformExportPresetResolver.Resolve(preset);
        _currentSettings.PlatformExportPreset = preset;
        _currentSettings.OutputLayoutPreset = defaults.LayoutPreset;
        _currentSettings.OutputWidth = defaults.OutputWidth;
        _currentSettings.OutputHeight = defaults.OutputHeight;
        _currentSettings.OutputFps = defaults.OutputFps;
        _currentSettings.OutputBitrateMbps = defaults.OutputBitrateMbps;
        _currentSettings.OutputFormat = defaults.OutputFormat;
        SyncControlsFromCurrentSettings();
    }

    private void MaybeResetPlatformPreset(object sender)
    {
        if (_isSyncingPresetUi || PlatformPresetCombo.SelectedIndex == 0)
            return;

        if (ReferenceEquals(sender, LayoutCombo)
            || ReferenceEquals(sender, FormatCombo)
            || ReferenceEquals(sender, BitrateSlider))
        {
            _isSyncingPresetUi = true;
            try
            {
                PlatformPresetCombo.SelectedIndex = 0;
            }
            finally
            {
                _isSyncingPresetUi = false;
            }

            _currentSettings.PlatformExportPreset = PlatformExportPreset.Custom;
        }
    }

    private void RefreshDisplayState()
    {
        bool isGif = FormatCombo.SelectedIndex == 1;

        PaddingValueText.Text = $"{(int)PaddingSlider.Value} px";
        CornerValueText.Text = $"{(int)CornerRadiusSlider.Value} px";
        ZoomValueText.Text = $"{ZoomLevelSlider.Value:F1}x";
        FocusRegionLeftValueText.Text = $"{FocusRegionLeftSlider.Value:F0}%";
        FocusRegionTopValueText.Text = $"{FocusRegionTopSlider.Value:F0}%";
        FocusRegionWidthValueText.Text = $"{FocusRegionWidthSlider.Value:F0}%";
        FocusRegionHeightValueText.Text = $"{FocusRegionHeightSlider.Value:F0}%";
        FocusRegionDimValueText.Text = $"{FocusRegionDimSlider.Value:F0}%";
        ContentMaskLeftValueText.Text = $"{ContentMaskLeftSlider.Value:F0}%";
        ContentMaskTopValueText.Text = $"{ContentMaskTopSlider.Value:F0}%";
        ContentMaskWidthValueText.Text = $"{ContentMaskWidthSlider.Value:F0}%";
        ContentMaskHeightValueText.Text = $"{ContentMaskHeightSlider.Value:F0}%";
        ContentMaskOpacityValueText.Text = $"{ContentMaskOpacitySlider.Value:F0}%";
        BitrateValueText.Text = $"{(int)BitrateSlider.Value} Mbps";
        MotionBlurValueText.Text = $"{MotionBlurIntensitySlider.Value * 100:F0}%";
        KeyboardHudDurationValueText.Text = $"{(int)KeyboardHudDurationSlider.Value} ms";
        WebcamSizeValueText.Text = $"{(int)WebcamSizeSlider.Value}%";
        GifFpsValueText.Text = $"{(int)GifFpsSlider.Value} fps";
        GifWidthValueText.Text = $"{(int)GifWidthSlider.Value} px";
        SystemAudioGainValueText.Text = $"{SystemAudioGainSlider.Value:F0}%";
        MicrophoneAudioGainValueText.Text = $"{MicrophoneAudioGainSlider.Value:F0}%";

        GifSettingsSection.Visibility = isGif ? Visibility.Visible : Visibility.Collapsed;
        BitrateSection.Visibility = isGif ? Visibility.Collapsed : Visibility.Visible;
        AudioSection.Visibility = isGif ? Visibility.Collapsed : Visibility.Visible;
        FocusRegionControlsPanel.Visibility = FocusRegionToggle.IsOn ? Visibility.Visible : Visibility.Collapsed;
        ContentMaskControlsPanel.Visibility = ContentMaskToggle.IsOn ? Visibility.Visible : Visibility.Collapsed;
        ExportBtn.Content = isGif ? "Export GIF" : "Export Video";

        SystemAudioGainSlider.IsEnabled = SystemAudioToggle.IsOn && SystemAudioToggle.IsEnabled;
        MicrophoneAudioGainSlider.IsEnabled = MicrophoneAudioToggle.IsOn && MicrophoneAudioToggle.IsEnabled;
        AudioPolishCombo.IsEnabled = !isGif
            && ((SystemAudioToggle.IsEnabled && SystemAudioToggle.IsOn)
            || (MicrophoneAudioToggle.IsEnabled && MicrophoneAudioToggle.IsOn));

        UpdateOutputSummary();
        UpdateReusablePresetUiState();
    }

    private void UpdateOutputSummary()
    {
        if (_sessionData is null)
        {
            OutputSummaryText.Text = "--";
            return;
        }

        var settings = BuildSettings();
        var plan = ExportRenderPlanResolver.Resolve(
            settings,
            _sessionData.Metadata.TargetFps,
            _sessionData.Metadata.Width,
            _sessionData.Metadata.Height);

        string formatLabel = plan.IsGif ? "GIF" : "MP4";
        OutputSummaryText.Text = $"{plan.OutputWidth} x {plan.OutputHeight} · {formatLabel} · {plan.RenderFps} fps";
    }

    private void ApplyReusablePresetDocument(ExportPresetDocument document, string statusMessage)
    {
        _currentSettings = document.Settings.Clone();
        _selectedReusablePresetId = document.PresetId;
        _isReusablePresetDirty = false;
        LoadReusablePresets();
        SyncControlsFromCurrentSettings();
        SetReusablePresetStatus(statusMessage);
    }

    private void LoadReusablePresets()
    {
        var result = _presetStore.List();
        _presetSummaries = result.Presets;

        if (_selectedReusablePresetId is not null
            && !_presetSummaries.Any(p => string.Equals(p.PresetId, _selectedReusablePresetId, StringComparison.Ordinal)))
        {
            _selectedReusablePresetId = null;
            _isReusablePresetDirty = false;
        }

        _isSyncingPresetUi = true;
        try
        {
            ReusablePresetCombo.ItemsSource = _presetSummaries;
            ReusablePresetCombo.SelectedItem = _presetSummaries
                .FirstOrDefault(p => string.Equals(p.PresetId, _selectedReusablePresetId, StringComparison.Ordinal));
        }
        finally
        {
            _isSyncingPresetUi = false;
        }

        UpdateReusablePresetUiState();

        if (result.Warnings.Count > 0)
        {
            SetReusablePresetStatus($"Skipped {result.Warnings.Count} invalid preset file(s).");
        }
        else if (_selectedReusablePresetId is null && string.IsNullOrWhiteSpace(ReusablePresetStatusText.Text))
        {
            SetReusablePresetStatus(null);
        }
    }

    private void UpdateReusablePresetUiState()
    {
        bool hasSelectedPreset = _selectedReusablePresetId is not null;
        UpdateReusablePresetButton.IsEnabled = hasSelectedPreset && _isReusablePresetDirty;
        DeleteReusablePresetButton.IsEnabled = hasSelectedPreset;
        ExportReusablePresetButton.IsEnabled = hasSelectedPreset;
        ReusablePresetDirtyText.Visibility = hasSelectedPreset && _isReusablePresetDirty
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void SetReusablePresetStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            ReusablePresetStatusText.Text = string.Empty;
            ReusablePresetStatusText.Visibility = Visibility.Collapsed;
            return;
        }

        ReusablePresetStatusText.Text = status;
        ReusablePresetStatusText.Visibility = Visibility.Visible;
    }

    private async Task<string?> PromptForPresetNameAsync()
    {
        var nameBox = new TextBox
        {
            PlaceholderText = "Preset name",
        };

        var dialog = new ContentDialog
        {
            Title = "Save reusable preset",
            Content = nameBox,
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary)
            return null;

        string name = nameBox.Text?.Trim() ?? string.Empty;
        if (name.Length == 0)
            throw new InvalidOperationException("Preset name cannot be empty.");

        return name;
    }

    private async Task<bool> ConfirmDeleteReusablePresetAsync(string presetName)
    {
        var dialog = new ContentDialog
        {
            Title = "Delete reusable preset",
            Content = $"Delete preset \"{presetName}\"?",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot,
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private void InitializePicker(object picker)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
    }

    private static string SanitizeFileName(string value)
    {
        char[] invalidChars = Path.GetInvalidFileNameChars();
        var sanitized = new string(value
            .Select(ch => invalidChars.Contains(ch) ? '_' : ch)
            .ToArray())
            .Trim();

        return sanitized.Length == 0 ? "screenstudio-preset" : sanitized;
    }

    private void NormalizeFocusRegionControls()
    {
        double left = Math.Clamp(FocusRegionLeftSlider.Value, FocusRegionLeftSlider.Minimum, FocusRegionLeftSlider.Maximum);
        double top = Math.Clamp(FocusRegionTopSlider.Value, FocusRegionTopSlider.Minimum, FocusRegionTopSlider.Maximum);
        double width = Math.Clamp(FocusRegionWidthSlider.Value, FocusRegionWidthSlider.Minimum, FocusRegionWidthSlider.Maximum);
        double height = Math.Clamp(FocusRegionHeightSlider.Value, FocusRegionHeightSlider.Minimum, FocusRegionHeightSlider.Maximum);

        width = Math.Min(width, 100.0 - left);
        height = Math.Min(height, 100.0 - top);
        width = Math.Max(width, FocusRegionWidthSlider.Minimum);
        height = Math.Max(height, FocusRegionHeightSlider.Minimum);
        left = Math.Min(left, 100.0 - width);
        top = Math.Min(top, 100.0 - height);

        bool previousSyncState = _isSyncingSettingsUi;
        _isSyncingSettingsUi = true;
        try
        {
            FocusRegionLeftSlider.Value = left;
            FocusRegionTopSlider.Value = top;
            FocusRegionWidthSlider.Value = width;
            FocusRegionHeightSlider.Value = height;
        }
        finally
        {
            _isSyncingSettingsUi = previousSyncState;
        }
    }

    private void NormalizeContentMaskControls()
    {
        double left = Math.Clamp(ContentMaskLeftSlider.Value, ContentMaskLeftSlider.Minimum, ContentMaskLeftSlider.Maximum);
        double top = Math.Clamp(ContentMaskTopSlider.Value, ContentMaskTopSlider.Minimum, ContentMaskTopSlider.Maximum);
        double width = Math.Clamp(ContentMaskWidthSlider.Value, ContentMaskWidthSlider.Minimum, ContentMaskWidthSlider.Maximum);
        double height = Math.Clamp(ContentMaskHeightSlider.Value, ContentMaskHeightSlider.Minimum, ContentMaskHeightSlider.Maximum);

        width = Math.Min(width, 100.0 - left);
        height = Math.Min(height, 100.0 - top);
        width = Math.Max(width, ContentMaskWidthSlider.Minimum);
        height = Math.Max(height, ContentMaskHeightSlider.Minimum);
        left = Math.Min(left, 100.0 - width);
        top = Math.Min(top, 100.0 - height);

        bool previousSyncState = _isSyncingSettingsUi;
        _isSyncingSettingsUi = true;
        try
        {
            ContentMaskLeftSlider.Value = left;
            ContentMaskTopSlider.Value = top;
            ContentMaskWidthSlider.Value = width;
            ContentMaskHeightSlider.Value = height;
        }
        finally
        {
            _isSyncingSettingsUi = previousSyncState;
        }
    }

    private bool ShouldRefreshPreviewForSettingChange(object sender)
        => ReferenceEquals(sender, FocusRegionToggle)
        || ReferenceEquals(sender, FocusRegionLeftSlider)
        || ReferenceEquals(sender, FocusRegionTopSlider)
        || ReferenceEquals(sender, FocusRegionWidthSlider)
        || ReferenceEquals(sender, FocusRegionHeightSlider)
        || ReferenceEquals(sender, FocusRegionDimSlider)
        || ReferenceEquals(sender, ContentMaskToggle)
        || ReferenceEquals(sender, ContentMaskLeftSlider)
        || ReferenceEquals(sender, ContentMaskTopSlider)
        || ReferenceEquals(sender, ContentMaskWidthSlider)
        || ReferenceEquals(sender, ContentMaskHeightSlider)
        || ReferenceEquals(sender, ContentMaskOpacitySlider);

    private static double ClampEditedMs(double editedMs, double editedDurationMs)
        => Math.Min(Math.Max(0, editedMs), editedDurationMs);

    private static bool RequiresBackwardPlaybackReset(double? lastRenderedEditedMs, double requestedEditedMs)
        => lastRenderedEditedMs.HasValue
        && requestedEditedMs + 0.01 < lastRenderedEditedMs.Value;

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        PausePreviewPlayback();
        InvalidatePreviewPlaybackSession();
        _previewPlaybackTimer.Tick -= OnPreviewPlaybackTick;
        Closed -= OnWindowClosed;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }
}
