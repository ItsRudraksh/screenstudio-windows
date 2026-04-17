using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.Presets;
using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Rectangle = Microsoft.UI.Xaml.Shapes.Rectangle;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace ScreenStudio.App;

/// <summary>
/// Export window: settings + preview + export progress.
/// </summary>
public sealed partial class ExportWindow : Window
{
    private enum ManualZoomTimelineDragMode
    {
        None,
        Move,
        ResizeStart,
        ResizeEnd,
    }

    private enum ManualZoomOverlayDragMode
    {
        None,
        Move,
        ResizeTopLeft,
        ResizeTopRight,
        ResizeBottomLeft,
        ResizeBottomRight,
    }

    private enum WebcamLayoutTimelineDragMode
    {
        None,
        Move,
        ResizeStart,
        ResizeEnd,
    }

    private enum CursorVisibilityTimelineDragMode
    {
        None,
        Move,
        ResizeStart,
        ResizeEnd,
    }

    private enum SegmentVolumeTimelineDragMode
    {
        None,
        Move,
        ResizeStart,
        ResizeEnd,
    }

    private enum ReusablePresetImportResolution
    {
        Cancel,
        ReplaceExisting,
        ImportAsCopy,
    }

    private enum CropOverlayDragMode
    {
        None,
        Move,
        ResizeTopLeft,
        ResizeTopRight,
        ResizeBottomLeft,
        ResizeBottomRight,
    }

    private enum OutputSizeSelection
    {
        PlatformDefault,
        Landscape1080p,
        Square1080,
        Portrait4x5,
        Vertical1080x1920,
        Custom,
    }

    private readonly string _sessionDir;
    private readonly ExportPresetStore _presetStore;
    private readonly DispatcherTimer _previewPlaybackTimer;
    private readonly Stopwatch _previewPlaybackClock = new();
    private readonly object _previewPlaybackSessionGate = new();
    private RecordingSessionData? _sessionData;
    private CancellationTokenSource? _cts;
    private PreviewPlaybackSession? _previewPlaybackSession;
    private PreviewAudioSession? _previewAudioSession;
    private ExportSettings? _previewPlaybackSettingsSnapshot;
    private ExportSettings _currentSettings = new();
    private IReadOnlyList<ExportPresetSummary> _presetSummaries = Array.Empty<ExportPresetSummary>();
    private bool _isExporting;
    private bool _isPreviewPlaying;
    private bool _previewStillRenderInFlight;
    private bool _previewPlaybackRenderInFlight;
    private bool _ready;  // true once InitializeComponent has fully run
    private bool _timelineUiUpdating;
    private bool _isSyncingPresetUi;
    private bool _isSyncingSettingsUi;
    private bool _isReusablePresetDirty;
    private bool _isManualZoomUiUpdating;
    private bool _isWebcamLayoutUiUpdating;
    private bool _isCursorVisibilityUiUpdating;
    private bool _isSegmentVolumeUiUpdating;
    private double? _pendingPlaybackEditedMs;
    private double _playbackStartEditedMs;
    private long _previewStateVersion;
    private long _previewPlaybackRequestVersion;
    private long _audioWaveformRefreshVersion;
    private string? _selectedManualZoomRegionId;
    private string? _selectedWebcamLayoutEventId;
    private string? _selectedCursorVisibilityRangeId;
    private string? _selectedSegmentVolumeRangeId;
    private string? _selectedReusablePresetId;
    private string? _sessionLoadError;
    private IReadOnlyList<TypingBurstSuggestion> _typingBurstSuggestions = Array.Empty<TypingBurstSuggestion>();
    private IReadOnlyList<TypingBurstSuggestionListItem> _visibleTypingBurstSuggestions = Array.Empty<TypingBurstSuggestionListItem>();
    private readonly HashSet<TypingBurstSuggestionReviewKey> _dismissedTypingBurstSuggestionKeys = [];
    private TypingBurstSuggestionReviewKey? _selectedTypingBurstSuggestionKey;
    private bool _isTypingBurstSuggestionSelectionUpdating;
    private bool _isManualZoomTimelineDragging;
    private string? _manualZoomTimelineDragRegionId;
    private ManualZoomTimelineDragMode _manualZoomTimelineDragMode;
    private Point _manualZoomTimelineDragStartPoint;
    private double _manualZoomTimelineDragOriginalStartMs;
    private double _manualZoomTimelineDragOriginalEndMs;
    private double? _manualZoomTimelinePreviewStartMs;
    private double? _manualZoomTimelinePreviewEndMs;
    private bool _isWebcamLayoutTimelineDragging;
    private string? _webcamLayoutTimelineDragEventId;
    private WebcamLayoutTimelineDragMode _webcamLayoutTimelineDragMode;
    private Point _webcamLayoutTimelineDragStartPoint;
    private double _webcamLayoutTimelineDragOriginalStartMs;
    private double _webcamLayoutTimelineDragOriginalEndMs;
    private double? _webcamLayoutTimelinePreviewStartMs;
    private double? _webcamLayoutTimelinePreviewEndMs;
    private bool _isCursorVisibilityTimelineDragging;
    private string? _cursorVisibilityTimelineDragRangeId;
    private CursorVisibilityTimelineDragMode _cursorVisibilityTimelineDragMode;
    private Point _cursorVisibilityTimelineDragStartPoint;
    private double _cursorVisibilityTimelineDragOriginalStartMs;
    private double _cursorVisibilityTimelineDragOriginalEndMs;
    private double? _cursorVisibilityTimelinePreviewStartMs;
    private double? _cursorVisibilityTimelinePreviewEndMs;
    private bool _isSegmentVolumeTimelineDragging;
    private string? _segmentVolumeTimelineDragRangeId;
    private SegmentVolumeTimelineDragMode _segmentVolumeTimelineDragMode;
    private Point _segmentVolumeTimelineDragStartPoint;
    private double _segmentVolumeTimelineDragOriginalStartMs;
    private double _segmentVolumeTimelineDragOriginalEndMs;
    private double? _segmentVolumeTimelinePreviewStartMs;
    private double? _segmentVolumeTimelinePreviewEndMs;
    private bool _isManualZoomOverlayDragging;
    private ManualZoomOverlayDragMode _manualZoomOverlayDragMode;
    private Point _manualZoomOverlayDragStartPoint;
    private ManualZoomFrameRect _manualZoomOverlayDragOriginalRect;
    private ManualZoomFrameRect? _manualZoomOverlayPreviewRect;
    private bool _isCropOverlayDragging;
    private CropOverlayDragMode _cropOverlayDragMode;
    private Point _cropOverlayDragStartPoint;
    private OutputRectF _cropOverlayDragOriginalRect;
    private OutputRectF? _cropOverlayPreviewRect;
    private double? _pendingStillPreviewEditedMs;
    private long _stillPreviewRequestVersion;
    private PreviewFrameResult? _latestPreviewFrame;
    private readonly SoftwareBitmapSource _previewBitmapSource = new();
    private CommandPaletteDialog? _commandPaletteDialog;

    private readonly record struct ManualZoomTimelineInteraction(string RegionId, ManualZoomTimelineDragMode Mode);
    private readonly record struct WebcamLayoutTimelineInteraction(string EventId, WebcamLayoutTimelineDragMode Mode);
    private readonly record struct CursorVisibilityTimelineInteraction(string RangeId, CursorVisibilityTimelineDragMode Mode);
    private readonly record struct SegmentVolumeTimelineInteraction(string RangeId, SegmentVolumeTimelineDragMode Mode);
    private readonly record struct ManualZoomPreviewLayout(double OffsetX, double OffsetY, double Width, double Height);
    private readonly record struct OutputDimensions(int Width, int Height);
    private readonly record struct AudioWaveformLaneModel(string Title, string SourceName, float[] Peaks);

    private sealed class TypingBurstSuggestionListItem
    {
        public TypingBurstSuggestionListItem(TypingBurstSuggestion suggestion)
        {
            Suggestion = suggestion;
            ReviewKey = TypingBurstSuggestionReviewOperations.CreateReviewKey(suggestion);
        }

        public TypingBurstSuggestion Suggestion { get; }

        public TypingBurstSuggestionReviewKey ReviewKey { get; }

        public string Summary
            => $"{Suggestion.EditedStartMs / 1000.0:F2}s-{Suggestion.EditedEndMs / 1000.0:F2}s | {Suggestion.SuggestedSpeedFactor:F1}x | {Suggestion.KeyCount} keys";
    }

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
            _currentSettings = _sessionData.InitialExportSettings?.Clone() ?? new ExportSettings();
            if (_sessionData.Capabilities.SupportsContinuousWebcamVideo && _sessionData.Metadata.WebcamCaptured)
            {
                WebcamPipSection.Visibility = Visibility.Visible;
                WebcamLayoutTimelineSection.Visibility = Visibility.Visible;
                WebcamLayoutDetailSection.Visibility = Visibility.Visible;
            }

            RefreshTimelineUi();
            RefreshAudioUi();
            RefreshManualZoomUi();
            RefreshWebcamLayoutUi();
            RefreshCursorVisibilityUi();
            RefreshSegmentVolumeUi();
        }
        catch (Exception ex)
        {
            _sessionLoadError = ex.Message;
            PreviewPlaceholder.Text = $"Session load failed: {ex.Message}";
            ExportStatusText.Text = $"Session load failed: {ex.Message}";
            ExportBtn.IsEnabled = false;
        }

        SyncControlsFromCurrentSettings();
        CaptureSettingsFromControls(trackPresetDirty: false);
        RefreshDisplayState();
        LoadReusablePresets();

        if (_sessionLoadError is null)
        {
            RequestStillPreview();
        }
    }

    private async void OnCommandPaletteInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await ShowCommandPaletteAsync();
    }

    // ── Settings change handlers ──────────────────────────────────────────────

    private void OnSettingChanged(object sender, object e)
    {
        if (!_ready || _isSyncingSettingsUi)
            return;

        MaybeResetPlatformPreset(sender);
        CaptureSettingsFromControls(trackPresetDirty: true);
        RefreshDisplayState();

        if (ShouldRefreshAudioWaveformsForSettingChange(sender))
            RefreshAudioWaveformUi();

        bool shouldRefreshPreview = ShouldRefreshPreviewForSettingChange(sender);
        if (_isPreviewPlaying || shouldRefreshPreview)
        {
            PausePreviewPlayback();
            InvalidatePreviewPlaybackSession();
        }

        if (shouldRefreshPreview)
            RequestStillPreview(PlayheadSlider.Value * 1000.0);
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
        RequestStillPreview(PlayheadSlider.Value * 1000.0);
    }

    private void OnOutputSizeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _isSyncingSettingsUi)
            return;

        if (TryGetSelectedOutputDimensions(out OutputDimensions dimensions))
        {
            _isSyncingSettingsUi = true;
            try
            {
                OutputWidthBox.Value = dimensions.Width;
                OutputHeightBox.Value = dimensions.Height;
            }
            finally
            {
                _isSyncingSettingsUi = false;
            }
        }

        OnSettingChanged(sender, e);
    }

    private void OnOutputSizeDimensionChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_ready || _isSyncingSettingsUi)
            return;

        if ((OutputSizeSelection)OutputSizeCombo.SelectedIndex != OutputSizeSelection.Custom)
        {
            _isSyncingSettingsUi = true;
            try
            {
                OutputSizeCombo.SelectedIndex = (int)OutputSizeSelection.Custom;
            }
            finally
            {
                _isSyncingSettingsUi = false;
            }
        }

        OnSettingChanged(sender, args);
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
        RequestStillPreview(PlayheadSlider.Value * 1000.0);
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
        RequestStillPreview(PlayheadSlider.Value * 1000.0);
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
        RequestStillPreview(PlayheadSlider.Value * 1000.0);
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
        RequestStillPreview(PlayheadSlider.Value * 1000.0);
    }

    private async void OnResetCropClick(object sender, RoutedEventArgs e)
    {
        if (!_ready)
            return;

        _isSyncingSettingsUi = true;
        try
        {
            CropToggle.IsOn = false;
            CropEditOverlayToggle.IsChecked = true;
            CropLeftBox.Value = 0;
            CropTopBox.Value = 0;
            CropWidthBox.Value = 100;
            CropHeightBox.Value = 100;
        }
        finally
        {
            _isSyncingSettingsUi = false;
        }

        CaptureSettingsFromControls(trackPresetDirty: true);
        RefreshDisplayState();
        PausePreviewPlayback();
        InvalidatePreviewPlaybackSession();
        RequestStillPreview(PlayheadSlider.Value * 1000.0);
    }

    private void OnCropNumericChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_ready || _isSyncingSettingsUi)
            return;

        NormalizeCropControls();
        CaptureSettingsFromControls(trackPresetDirty: true);
        RefreshDisplayState();
        PausePreviewPlayback();
        InvalidatePreviewPlaybackSession();
        RequestStillPreview(PlayheadSlider.Value * 1000.0);
    }

    private async void OnAddManualZoomRegionClick(object sender, RoutedEventArgs e)
        => await AddManualZoomRegionAsync(preferSelectionRange: false);

    private async void OnAddManualZoomFromSelectionClick(object sender, RoutedEventArgs e)
        => await AddManualZoomRegionAsync(preferSelectionRange: true);

    private async void OnDeleteManualZoomRegionClick(object sender, RoutedEventArgs e)
    {
        if (_selectedManualZoomRegionId is null)
            return;

        string selectedId = _selectedManualZoomRegionId;
        await ApplyManualZoomEditAsync(
            document => ManualZoomEditOperations.DeleteRegion(document, selectedId),
            "Manual zoom region deleted.");
    }

    private async void OnClearManualZoomRegionsClick(object sender, RoutedEventArgs e)
    {
        await ApplyManualZoomEditAsync(
            ManualZoomEditOperations.ClearRegions,
            "Manual zoom regions cleared.");
    }

    private async void OnManualZoomTimingChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_isManualZoomUiUpdating || _selectedManualZoomRegionId is null)
            return;

        string selectedId = _selectedManualZoomRegionId;
        double requestedStartMs = Math.Min(ManualZoomStartBox.Value, ManualZoomEndBox.Value) * 1000.0;
        double requestedEndMs = Math.Max(ManualZoomStartBox.Value, ManualZoomEndBox.Value) * 1000.0;

        await ApplyManualZoomEditAsync(
            document =>
            {
                var current = document.Regions.FirstOrDefault(region => string.Equals(region.Id, selectedId, StringComparison.Ordinal));
                if (current is null)
                    return document;

                ManualZoomDocument updated = requestedStartMs <= current.EditedStartMs
                    ? ManualZoomEditOperations.ResizeRegionStart(document, selectedId, requestedStartMs)
                    : ManualZoomEditOperations.ResizeRegionEnd(document, selectedId, requestedEndMs);

                updated = requestedStartMs <= current.EditedStartMs
                    ? ManualZoomEditOperations.ResizeRegionEnd(updated, selectedId, requestedEndMs)
                    : ManualZoomEditOperations.ResizeRegionStart(updated, selectedId, requestedStartMs);

                return updated;
            },
            "Manual zoom timing updated.",
            selectedId);
    }

    private async void OnManualZoomGeometryChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_isManualZoomUiUpdating || _selectedManualZoomRegionId is null)
            return;

        string selectedId = _selectedManualZoomRegionId;
        double aspectRatio = GetManualZoomSourceAspectRatio();
        double requestedLeft = ManualZoomLeftBox.Value / 100.0;
        double requestedTop = ManualZoomTopBox.Value / 100.0;
        double requestedWidth = ManualZoomWidthBox.Value / 100.0;
        if (ReferenceEquals(sender, ManualZoomHeightBox))
            requestedWidth = (ManualZoomHeightBox.Value / 100.0) * aspectRatio;

        ManualZoomFrameRect normalizedRect = NormalizeManualZoomFrameRect(new ManualZoomFrameRect(
            (float)requestedLeft,
            (float)requestedTop,
            (float)requestedWidth,
            (float)(requestedWidth / aspectRatio)));

        await ApplyManualZoomEditAsync(
            document => ManualZoomEditOperations.UpdateRegionGeometry(
                document,
                selectedId,
                normalizedRect.Left,
                normalizedRect.Top,
                normalizedRect.Width,
                normalizedRect.Height,
                zoomLevelOverride: null),
            "Manual zoom focus updated.",
            selectedId);
    }

    private async void OnAddWebcamLayoutEventClick(object sender, RoutedEventArgs e)
        => await AddWebcamLayoutEventAsync();

    private async void OnAddCursorVisibilityRangeClick(object sender, RoutedEventArgs e)
        => await AddCursorVisibilityRangeAsync();

    private async void OnAddSegmentVolumeRangeClick(object sender, RoutedEventArgs e)
        => await AddSegmentVolumeRangeAsync();

    private async void OnDeleteWebcamLayoutEventClick(object sender, RoutedEventArgs e)
    {
        if (_selectedWebcamLayoutEventId is null)
            return;

        string selectedId = _selectedWebcamLayoutEventId;
        await ApplyWebcamLayoutEditAsync(
            document => WebcamLayoutEditOperations.DeleteEvent(document, selectedId),
            "Webcam layout event deleted.");
    }

    private async void OnClearWebcamLayoutEventsClick(object sender, RoutedEventArgs e)
    {
        await ApplyWebcamLayoutEditAsync(
            WebcamLayoutEditOperations.ClearEvents,
            "Webcam layout events cleared.");
    }

    private async void OnDeleteCursorVisibilityRangeClick(object sender, RoutedEventArgs e)
    {
        if (_selectedCursorVisibilityRangeId is null)
            return;

        string selectedId = _selectedCursorVisibilityRangeId;
        await ApplyCursorVisibilityEditAsync(
            document => CursorVisibilityEditOperations.DeleteRange(document, selectedId),
            "Cursor visibility range deleted.");
    }

    private async void OnClearCursorVisibilityRangesClick(object sender, RoutedEventArgs e)
    {
        await ApplyCursorVisibilityEditAsync(
            CursorVisibilityEditOperations.ClearRanges,
            "Cursor visibility ranges cleared.");
    }

    private async void OnDeleteSegmentVolumeRangeClick(object sender, RoutedEventArgs e)
    {
        if (_selectedSegmentVolumeRangeId is null)
            return;

        string selectedId = _selectedSegmentVolumeRangeId;
        await ApplySegmentVolumeEditAsync(
            document => SegmentVolumeEditOperations.DeleteRange(document, selectedId),
            "Segment volume range deleted.");
    }

    private async void OnClearSegmentVolumeRangesClick(object sender, RoutedEventArgs e)
    {
        await ApplySegmentVolumeEditAsync(
            SegmentVolumeEditOperations.ClearRanges,
            "Segment volume ranges cleared.");
    }

    private async void OnWebcamLayoutTimingChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_isWebcamLayoutUiUpdating || _selectedWebcamLayoutEventId is null)
            return;

        string selectedId = _selectedWebcamLayoutEventId;
        double requestedStartMs = Math.Min(WebcamLayoutStartBox.Value, WebcamLayoutEndBox.Value) * 1000.0;
        double requestedEndMs = Math.Max(WebcamLayoutStartBox.Value, WebcamLayoutEndBox.Value) * 1000.0;

        await ApplyWebcamLayoutEditAsync(
            document => WebcamLayoutEditOperations.SetEventRange(document, selectedId, requestedStartMs, requestedEndMs),
            "Webcam layout timing updated.",
            selectedId);
    }

    private async void OnWebcamLayoutModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isWebcamLayoutUiUpdating || _selectedWebcamLayoutEventId is null)
            return;

        string selectedId = _selectedWebcamLayoutEventId;
        WebcamLayoutMode mode = (WebcamLayoutMode)Math.Max(0, WebcamLayoutModeCombo.SelectedIndex);

        await ApplyWebcamLayoutEditAsync(
            document => WebcamLayoutEditOperations.SetMode(document, selectedId, mode),
            "Webcam layout mode updated.",
            selectedId);
    }

    private async void OnCursorVisibilityTimingChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_isCursorVisibilityUiUpdating || _selectedCursorVisibilityRangeId is null)
            return;

        string selectedId = _selectedCursorVisibilityRangeId;
        double requestedStartMs = Math.Min(CursorVisibilityStartBox.Value, CursorVisibilityEndBox.Value) * 1000.0;
        double requestedEndMs = Math.Max(CursorVisibilityStartBox.Value, CursorVisibilityEndBox.Value) * 1000.0;

        await ApplyCursorVisibilityEditAsync(
            document => CursorVisibilityEditOperations.SetRange(document, selectedId, requestedStartMs, requestedEndMs),
            "Cursor visibility timing updated.",
            selectedId);
    }

    private async void OnSegmentVolumeTimingChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_isSegmentVolumeUiUpdating || _selectedSegmentVolumeRangeId is null)
            return;

        string selectedId = _selectedSegmentVolumeRangeId;
        double requestedStartMs = Math.Min(SegmentVolumeStartBox.Value, SegmentVolumeEndBox.Value) * 1000.0;
        double requestedEndMs = Math.Max(SegmentVolumeStartBox.Value, SegmentVolumeEndBox.Value) * 1000.0;

        await ApplySegmentVolumeEditAsync(
            document => SegmentVolumeEditOperations.SetRange(document, selectedId, requestedStartMs, requestedEndMs),
            "Segment volume timing updated.",
            selectedId);
    }

    private async void OnSegmentVolumeGainChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_isSegmentVolumeUiUpdating || _selectedSegmentVolumeRangeId is null)
            return;

        string selectedId = _selectedSegmentVolumeRangeId;
        double normalizedGain = SanitizeNumberBoxValue(SegmentVolumeGainBox.Value, 100, 0, 200) / 100.0;

        await ApplySegmentVolumeEditAsync(
            document => SegmentVolumeEditOperations.SetGain(document, selectedId, normalizedGain),
            "Segment volume gain updated.",
            selectedId);
    }

    private void OnWebcamLayoutTimelineCanvasSizeChanged(object sender, SizeChangedEventArgs e)
        => RenderWebcamLayoutTimeline();

    private void OnCursorVisibilityTimelineCanvasSizeChanged(object sender, SizeChangedEventArgs e)
        => RenderCursorVisibilityTimeline();

    private void OnSegmentVolumeTimelineCanvasSizeChanged(object sender, SizeChangedEventArgs e)
        => RenderSegmentVolumeTimeline();

    private void OnWebcamLayoutTimelinePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isWebcamLayoutTimelineDragging || _sessionData is null || _webcamLayoutTimelineDragEventId is null)
            return;

        Point point = e.GetCurrentPoint(WebcamLayoutTimelineCanvas).Position;
        double deltaPixels = point.X - _webcamLayoutTimelineDragStartPoint.X;
        double durationMs = GetEditedDurationMs();
        double canvasWidth = WebcamLayoutTimelineCanvas.ActualWidth;
        if (durationMs <= 0 || canvasWidth <= 1)
            return;

        double deltaMs = (deltaPixels / canvasWidth) * durationMs;
        WebcamLayoutDocument previewDocument = _webcamLayoutTimelineDragMode switch
        {
            WebcamLayoutTimelineDragMode.Move => WebcamLayoutEditOperations.MoveEvent(
                _sessionData.WebcamLayout,
                _webcamLayoutTimelineDragEventId,
                deltaMs),
            WebcamLayoutTimelineDragMode.ResizeStart => WebcamLayoutEditOperations.SetEventStart(
                _sessionData.WebcamLayout,
                _webcamLayoutTimelineDragEventId,
                _webcamLayoutTimelineDragOriginalStartMs + deltaMs),
            WebcamLayoutTimelineDragMode.ResizeEnd => WebcamLayoutEditOperations.SetEventEnd(
                _sessionData.WebcamLayout,
                _webcamLayoutTimelineDragEventId,
                _webcamLayoutTimelineDragOriginalEndMs + deltaMs),
            _ => _sessionData.WebcamLayout,
        };

        WebcamLayoutEvent? previewEvent = previewDocument.Events
            .FirstOrDefault(webcamEvent => string.Equals(webcamEvent.Id, _webcamLayoutTimelineDragEventId, StringComparison.Ordinal));
        if (previewEvent is null)
            return;

        _webcamLayoutTimelinePreviewStartMs = previewEvent.EditedStartMs;
        _webcamLayoutTimelinePreviewEndMs = previewEvent.EditedEndMs;
        RenderWebcamLayoutTimeline();
        e.Handled = true;
    }

    private async void OnWebcamLayoutTimelinePointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isWebcamLayoutTimelineDragging || _webcamLayoutTimelineDragEventId is null)
            return;

        string eventId = _webcamLayoutTimelineDragEventId;
        WebcamLayoutTimelineDragMode dragMode = _webcamLayoutTimelineDragMode;
        double? previewStartMs = _webcamLayoutTimelinePreviewStartMs;
        double? previewEndMs = _webcamLayoutTimelinePreviewEndMs;
        double originalStartMs = _webcamLayoutTimelineDragOriginalStartMs;
        double originalEndMs = _webcamLayoutTimelineDragOriginalEndMs;
        EndWebcamLayoutTimelineDrag();

        if (!previewStartMs.HasValue || !previewEndMs.HasValue)
            return;

        switch (dragMode)
        {
            case WebcamLayoutTimelineDragMode.Move:
            {
                double deltaMs = previewStartMs.Value - originalStartMs;
                if (Math.Abs(deltaMs) < 0.1)
                    return;

                await ApplyWebcamLayoutEditAsync(
                    document => WebcamLayoutEditOperations.MoveEvent(document, eventId, deltaMs),
                    "Webcam layout range moved.",
                    eventId);
                break;
            }
            case WebcamLayoutTimelineDragMode.ResizeStart:
                if (Math.Abs(previewStartMs.Value - originalStartMs) < 0.1)
                    return;

                await ApplyWebcamLayoutEditAsync(
                    document => WebcamLayoutEditOperations.SetEventStart(document, eventId, previewStartMs.Value),
                    "Webcam layout timing updated.",
                    eventId);
                break;
            case WebcamLayoutTimelineDragMode.ResizeEnd:
                if (Math.Abs(previewEndMs.Value - originalEndMs) < 0.1)
                    return;

                await ApplyWebcamLayoutEditAsync(
                    document => WebcamLayoutEditOperations.SetEventEnd(document, eventId, previewEndMs.Value),
                    "Webcam layout timing updated.",
                    eventId);
                break;
        }
    }

    private void OnWebcamLayoutTimelinePointerCaptureLost(object sender, PointerRoutedEventArgs e)
        => EndWebcamLayoutTimelineDrag();

    private void OnCursorVisibilityTimelinePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isCursorVisibilityTimelineDragging || _sessionData is null || _cursorVisibilityTimelineDragRangeId is null)
            return;

        Point point = e.GetCurrentPoint(CursorVisibilityTimelineCanvas).Position;
        double deltaPixels = point.X - _cursorVisibilityTimelineDragStartPoint.X;
        double durationMs = GetEditedDurationMs();
        double canvasWidth = CursorVisibilityTimelineCanvas.ActualWidth;
        if (durationMs <= 0 || canvasWidth <= 1)
            return;

        double deltaMs = (deltaPixels / canvasWidth) * durationMs;
        CursorVisibilityDocument previewDocument = _cursorVisibilityTimelineDragMode switch
        {
            CursorVisibilityTimelineDragMode.Move => CursorVisibilityEditOperations.MoveRange(
                _sessionData.CursorVisibility,
                _cursorVisibilityTimelineDragRangeId,
                deltaMs),
            CursorVisibilityTimelineDragMode.ResizeStart => CursorVisibilityEditOperations.SetRangeStart(
                _sessionData.CursorVisibility,
                _cursorVisibilityTimelineDragRangeId,
                _cursorVisibilityTimelineDragOriginalStartMs + deltaMs),
            CursorVisibilityTimelineDragMode.ResizeEnd => CursorVisibilityEditOperations.SetRangeEnd(
                _sessionData.CursorVisibility,
                _cursorVisibilityTimelineDragRangeId,
                _cursorVisibilityTimelineDragOriginalEndMs + deltaMs),
            _ => _sessionData.CursorVisibility,
        };

        CursorVisibilityRange? previewRange = previewDocument.Ranges
            .FirstOrDefault(range => string.Equals(range.Id, _cursorVisibilityTimelineDragRangeId, StringComparison.Ordinal));
        if (previewRange is null)
            return;

        _cursorVisibilityTimelinePreviewStartMs = previewRange.EditedStartMs;
        _cursorVisibilityTimelinePreviewEndMs = previewRange.EditedEndMs;
        RenderCursorVisibilityTimeline();
        e.Handled = true;
    }

    private async void OnCursorVisibilityTimelinePointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isCursorVisibilityTimelineDragging || _cursorVisibilityTimelineDragRangeId is null)
            return;

        string rangeId = _cursorVisibilityTimelineDragRangeId;
        CursorVisibilityTimelineDragMode dragMode = _cursorVisibilityTimelineDragMode;
        double? previewStartMs = _cursorVisibilityTimelinePreviewStartMs;
        double? previewEndMs = _cursorVisibilityTimelinePreviewEndMs;
        double originalStartMs = _cursorVisibilityTimelineDragOriginalStartMs;
        double originalEndMs = _cursorVisibilityTimelineDragOriginalEndMs;
        EndCursorVisibilityTimelineDrag();

        if (!previewStartMs.HasValue || !previewEndMs.HasValue)
            return;

        switch (dragMode)
        {
            case CursorVisibilityTimelineDragMode.Move:
            {
                double deltaMs = previewStartMs.Value - originalStartMs;
                if (Math.Abs(deltaMs) < 0.1)
                    return;

                await ApplyCursorVisibilityEditAsync(
                    document => CursorVisibilityEditOperations.MoveRange(document, rangeId, deltaMs),
                    "Cursor visibility range moved.",
                    rangeId);
                break;
            }
            case CursorVisibilityTimelineDragMode.ResizeStart:
                if (Math.Abs(previewStartMs.Value - originalStartMs) < 0.1)
                    return;

                await ApplyCursorVisibilityEditAsync(
                    document => CursorVisibilityEditOperations.SetRangeStart(document, rangeId, previewStartMs.Value),
                    "Cursor visibility timing updated.",
                    rangeId);
                break;
            case CursorVisibilityTimelineDragMode.ResizeEnd:
                if (Math.Abs(previewEndMs.Value - originalEndMs) < 0.1)
                    return;

                await ApplyCursorVisibilityEditAsync(
                    document => CursorVisibilityEditOperations.SetRangeEnd(document, rangeId, previewEndMs.Value),
                    "Cursor visibility timing updated.",
                    rangeId);
                break;
        }
    }

    private void OnCursorVisibilityTimelinePointerCaptureLost(object sender, PointerRoutedEventArgs e)
        => EndCursorVisibilityTimelineDrag();

    private void OnSegmentVolumeTimelinePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isSegmentVolumeTimelineDragging || _sessionData is null || _segmentVolumeTimelineDragRangeId is null)
            return;

        Point point = e.GetCurrentPoint(SegmentVolumeTimelineCanvas).Position;
        double deltaPixels = point.X - _segmentVolumeTimelineDragStartPoint.X;
        double durationMs = GetEditedDurationMs();
        double canvasWidth = SegmentVolumeTimelineCanvas.ActualWidth;
        if (durationMs <= 0 || canvasWidth <= 1)
            return;

        double deltaMs = (deltaPixels / canvasWidth) * durationMs;
        SegmentVolumeDocument previewDocument = _segmentVolumeTimelineDragMode switch
        {
            SegmentVolumeTimelineDragMode.Move => SegmentVolumeEditOperations.MoveRange(
                _sessionData.SegmentVolume,
                _segmentVolumeTimelineDragRangeId,
                deltaMs),
            SegmentVolumeTimelineDragMode.ResizeStart => SegmentVolumeEditOperations.SetRangeStart(
                _sessionData.SegmentVolume,
                _segmentVolumeTimelineDragRangeId,
                _segmentVolumeTimelineDragOriginalStartMs + deltaMs),
            SegmentVolumeTimelineDragMode.ResizeEnd => SegmentVolumeEditOperations.SetRangeEnd(
                _sessionData.SegmentVolume,
                _segmentVolumeTimelineDragRangeId,
                _segmentVolumeTimelineDragOriginalEndMs + deltaMs),
            _ => _sessionData.SegmentVolume,
        };

        SegmentVolumeRange? previewRange = previewDocument.Ranges
            .FirstOrDefault(range => string.Equals(range.Id, _segmentVolumeTimelineDragRangeId, StringComparison.Ordinal));
        if (previewRange is null)
            return;

        _segmentVolumeTimelinePreviewStartMs = previewRange.EditedStartMs;
        _segmentVolumeTimelinePreviewEndMs = previewRange.EditedEndMs;
        RenderSegmentVolumeTimeline();
        e.Handled = true;
    }

    private async void OnSegmentVolumeTimelinePointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isSegmentVolumeTimelineDragging || _segmentVolumeTimelineDragRangeId is null)
            return;

        string rangeId = _segmentVolumeTimelineDragRangeId;
        SegmentVolumeTimelineDragMode dragMode = _segmentVolumeTimelineDragMode;
        double? previewStartMs = _segmentVolumeTimelinePreviewStartMs;
        double? previewEndMs = _segmentVolumeTimelinePreviewEndMs;
        double originalStartMs = _segmentVolumeTimelineDragOriginalStartMs;
        double originalEndMs = _segmentVolumeTimelineDragOriginalEndMs;
        EndSegmentVolumeTimelineDrag();

        if (!previewStartMs.HasValue || !previewEndMs.HasValue)
            return;

        switch (dragMode)
        {
            case SegmentVolumeTimelineDragMode.Move:
            {
                double deltaMs = previewStartMs.Value - originalStartMs;
                if (Math.Abs(deltaMs) < 0.1)
                    return;

                await ApplySegmentVolumeEditAsync(
                    document => SegmentVolumeEditOperations.MoveRange(document, rangeId, deltaMs),
                    "Segment volume range moved.",
                    rangeId);
                break;
            }
            case SegmentVolumeTimelineDragMode.ResizeStart:
                if (Math.Abs(previewStartMs.Value - originalStartMs) < 0.1)
                    return;

                await ApplySegmentVolumeEditAsync(
                    document => SegmentVolumeEditOperations.SetRangeStart(document, rangeId, previewStartMs.Value),
                    "Segment volume timing updated.",
                    rangeId);
                break;
            case SegmentVolumeTimelineDragMode.ResizeEnd:
                if (Math.Abs(previewEndMs.Value - originalEndMs) < 0.1)
                    return;

                await ApplySegmentVolumeEditAsync(
                    document => SegmentVolumeEditOperations.SetRangeEnd(document, rangeId, previewEndMs.Value),
                    "Segment volume timing updated.",
                    rangeId);
                break;
        }
    }

    private void OnSegmentVolumeTimelinePointerCaptureLost(object sender, PointerRoutedEventArgs e)
        => EndSegmentVolumeTimelineDrag();

    private void OnManualZoomTimelineCanvasSizeChanged(object sender, SizeChangedEventArgs e)
        => RenderManualZoomTimeline();

    private void OnManualZoomTimelinePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isManualZoomTimelineDragging || _sessionData is null || _manualZoomTimelineDragRegionId is null)
            return;

        Point point = e.GetCurrentPoint(ManualZoomTimelineCanvas).Position;
        double deltaPixels = point.X - _manualZoomTimelineDragStartPoint.X;
        double durationMs = GetEditedDurationMs();
        double canvasWidth = ManualZoomTimelineCanvas.ActualWidth;
        if (durationMs <= 0 || canvasWidth <= 1)
            return;

        double deltaMs = (deltaPixels / canvasWidth) * durationMs;
        ManualZoomDocument previewDocument = _manualZoomTimelineDragMode switch
        {
            ManualZoomTimelineDragMode.Move => ManualZoomEditOperations.MoveRegion(_sessionData.ManualZoom, _manualZoomTimelineDragRegionId, deltaMs),
            ManualZoomTimelineDragMode.ResizeStart => ManualZoomEditOperations.ResizeRegionStart(
                _sessionData.ManualZoom,
                _manualZoomTimelineDragRegionId,
                _manualZoomTimelineDragOriginalStartMs + deltaMs),
            ManualZoomTimelineDragMode.ResizeEnd => ManualZoomEditOperations.ResizeRegionEnd(
                _sessionData.ManualZoom,
                _manualZoomTimelineDragRegionId,
                _manualZoomTimelineDragOriginalEndMs + deltaMs),
            _ => _sessionData.ManualZoom,
        };

        ManualZoomRegion? previewRegion = previewDocument.Regions
            .FirstOrDefault(region => string.Equals(region.Id, _manualZoomTimelineDragRegionId, StringComparison.Ordinal));
        if (previewRegion is null)
            return;

        _manualZoomTimelinePreviewStartMs = previewRegion.EditedStartMs;
        _manualZoomTimelinePreviewEndMs = previewRegion.EditedEndMs;
        RenderManualZoomTimeline();
        e.Handled = true;
    }

    private async void OnManualZoomTimelinePointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isManualZoomTimelineDragging || _manualZoomTimelineDragRegionId is null)
            return;

        string regionId = _manualZoomTimelineDragRegionId;
        ManualZoomTimelineDragMode dragMode = _manualZoomTimelineDragMode;
        double? previewStartMs = _manualZoomTimelinePreviewStartMs;
        double? previewEndMs = _manualZoomTimelinePreviewEndMs;
        double originalStartMs = _manualZoomTimelineDragOriginalStartMs;
        double originalEndMs = _manualZoomTimelineDragOriginalEndMs;
        EndManualZoomTimelineDrag();

        if (previewStartMs is null || previewEndMs is null)
            return;

        switch (dragMode)
        {
            case ManualZoomTimelineDragMode.Move:
            {
                double deltaMs = previewStartMs.Value - originalStartMs;
                if (Math.Abs(deltaMs) < 0.1)
                    return;

                await ApplyManualZoomEditAsync(
                    document => ManualZoomEditOperations.MoveRegion(document, regionId, deltaMs),
                    "Manual zoom region moved.",
                    regionId);
                break;
            }
            case ManualZoomTimelineDragMode.ResizeStart:
                if (Math.Abs(previewStartMs.Value - originalStartMs) < 0.1)
                    return;

                await ApplyManualZoomEditAsync(
                    document => ManualZoomEditOperations.ResizeRegionStart(document, regionId, previewStartMs.Value),
                    "Manual zoom timing updated.",
                    regionId);
                break;
            case ManualZoomTimelineDragMode.ResizeEnd:
                if (Math.Abs(previewEndMs.Value - originalEndMs) < 0.1)
                    return;

                await ApplyManualZoomEditAsync(
                    document => ManualZoomEditOperations.ResizeRegionEnd(document, regionId, previewEndMs.Value),
                    "Manual zoom timing updated.",
                    regionId);
                break;
        }
    }

    private void OnManualZoomTimelinePointerCaptureLost(object sender, PointerRoutedEventArgs e)
        => EndManualZoomTimelineDrag();

    private void OnPreviewSurfaceSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateManualZoomOverlay();
        UpdateCropOverlay();
    }

    private void OnManualZoomOverlayMovePressed(object sender, PointerRoutedEventArgs e)
        => BeginManualZoomOverlayDrag(e, ManualZoomOverlayDragMode.Move);

    private void OnManualZoomOverlayTopLeftHandlePressed(object sender, PointerRoutedEventArgs e)
        => BeginManualZoomOverlayDrag(e, ManualZoomOverlayDragMode.ResizeTopLeft);

    private void OnManualZoomOverlayTopRightHandlePressed(object sender, PointerRoutedEventArgs e)
        => BeginManualZoomOverlayDrag(e, ManualZoomOverlayDragMode.ResizeTopRight);

    private void OnManualZoomOverlayBottomLeftHandlePressed(object sender, PointerRoutedEventArgs e)
        => BeginManualZoomOverlayDrag(e, ManualZoomOverlayDragMode.ResizeBottomLeft);

    private void OnManualZoomOverlayBottomRightHandlePressed(object sender, PointerRoutedEventArgs e)
        => BeginManualZoomOverlayDrag(e, ManualZoomOverlayDragMode.ResizeBottomRight);

    private void OnManualZoomOverlayPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isManualZoomOverlayDragging || _sessionData is null)
            return;

        if (!TryGetManualZoomPreviewLayout(out ManualZoomPreviewLayout layout))
            return;

        Point point = e.GetCurrentPoint(ManualZoomOverlayCanvas).Position;
        double deltaX = (point.X - _manualZoomOverlayDragStartPoint.X) / layout.Width;
        double deltaY = (point.Y - _manualZoomOverlayDragStartPoint.Y) / layout.Height;

        _manualZoomOverlayPreviewRect = _manualZoomOverlayDragMode switch
        {
            ManualZoomOverlayDragMode.Move => MoveManualZoomFrameRect(_manualZoomOverlayDragOriginalRect, deltaX, deltaY),
            ManualZoomOverlayDragMode.ResizeTopLeft => ResizeManualZoomFrameRect(_manualZoomOverlayDragOriginalRect, ManualZoomOverlayDragMode.ResizeTopLeft, deltaX, deltaY),
            ManualZoomOverlayDragMode.ResizeTopRight => ResizeManualZoomFrameRect(_manualZoomOverlayDragOriginalRect, ManualZoomOverlayDragMode.ResizeTopRight, deltaX, deltaY),
            ManualZoomOverlayDragMode.ResizeBottomLeft => ResizeManualZoomFrameRect(_manualZoomOverlayDragOriginalRect, ManualZoomOverlayDragMode.ResizeBottomLeft, deltaX, deltaY),
            ManualZoomOverlayDragMode.ResizeBottomRight => ResizeManualZoomFrameRect(_manualZoomOverlayDragOriginalRect, ManualZoomOverlayDragMode.ResizeBottomRight, deltaX, deltaY),
            _ => _manualZoomOverlayDragOriginalRect,
        };

        UpdateManualZoomOverlay();
        e.Handled = true;
    }

    private async void OnManualZoomOverlayPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isManualZoomOverlayDragging || _selectedManualZoomRegionId is null)
            return;

        string regionId = _selectedManualZoomRegionId;
        ManualZoomFrameRect? previewRect = _manualZoomOverlayPreviewRect;
        ManualZoomFrameRect originalRect = _manualZoomOverlayDragOriginalRect;
        EndManualZoomOverlayDrag();
        if (previewRect is null)
            return;

        if (AreEquivalent(previewRect.Value, originalRect))
            return;

        await ApplyManualZoomEditAsync(
            document => ManualZoomEditOperations.UpdateRegionGeometry(
                document,
                regionId,
                previewRect.Value.Left,
                previewRect.Value.Top,
                previewRect.Value.Width,
                previewRect.Value.Height,
                zoomLevelOverride: null),
            "Manual zoom focus updated.",
            regionId);
    }

    private void OnManualZoomOverlayPointerCaptureLost(object sender, PointerRoutedEventArgs e)
        => EndManualZoomOverlayDrag();

    private void OnCropOverlayMovePressed(object sender, PointerRoutedEventArgs e)
        => BeginCropOverlayDrag(e, CropOverlayDragMode.Move);

    private void OnCropOverlayTopLeftHandlePressed(object sender, PointerRoutedEventArgs e)
        => BeginCropOverlayDrag(e, CropOverlayDragMode.ResizeTopLeft);

    private void OnCropOverlayTopRightHandlePressed(object sender, PointerRoutedEventArgs e)
        => BeginCropOverlayDrag(e, CropOverlayDragMode.ResizeTopRight);

    private void OnCropOverlayBottomLeftHandlePressed(object sender, PointerRoutedEventArgs e)
        => BeginCropOverlayDrag(e, CropOverlayDragMode.ResizeBottomLeft);

    private void OnCropOverlayBottomRightHandlePressed(object sender, PointerRoutedEventArgs e)
        => BeginCropOverlayDrag(e, CropOverlayDragMode.ResizeBottomRight);

    private void OnCropOverlayPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isCropOverlayDragging)
            return;

        if (!TryGetManualZoomPreviewLayout(out ManualZoomPreviewLayout layout))
            return;

        Point point = e.GetCurrentPoint(CropOverlayCanvas).Position;
        double deltaX = (point.X - _cropOverlayDragStartPoint.X) / layout.Width;
        double deltaY = (point.Y - _cropOverlayDragStartPoint.Y) / layout.Height;

        _cropOverlayPreviewRect = _cropOverlayDragMode switch
        {
            CropOverlayDragMode.Move => MoveCropOverlayRect(_cropOverlayDragOriginalRect, deltaX, deltaY),
            CropOverlayDragMode.ResizeTopLeft => ResizeCropOverlayRect(_cropOverlayDragOriginalRect, CropOverlayDragMode.ResizeTopLeft, deltaX, deltaY),
            CropOverlayDragMode.ResizeTopRight => ResizeCropOverlayRect(_cropOverlayDragOriginalRect, CropOverlayDragMode.ResizeTopRight, deltaX, deltaY),
            CropOverlayDragMode.ResizeBottomLeft => ResizeCropOverlayRect(_cropOverlayDragOriginalRect, CropOverlayDragMode.ResizeBottomLeft, deltaX, deltaY),
            CropOverlayDragMode.ResizeBottomRight => ResizeCropOverlayRect(_cropOverlayDragOriginalRect, CropOverlayDragMode.ResizeBottomRight, deltaX, deltaY),
            _ => _cropOverlayDragOriginalRect,
        };

        UpdateCropOverlay();
        e.Handled = true;
    }

    private async void OnCropOverlayPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isCropOverlayDragging || !_cropOverlayPreviewRect.HasValue)
            return;

        OutputRectF previewRect = _cropOverlayPreviewRect.Value;
        OutputRectF originalRect = _cropOverlayDragOriginalRect;
        EndCropOverlayDrag();

        if (AreEquivalent(previewRect, originalRect))
            return;

        await CommitCropRectAsync(previewRect);
    }

    private void OnCropOverlayPointerCaptureLost(object sender, PointerRoutedEventArgs e)
        => EndCropOverlayDrag();

    private void OnPlayPauseClick(object sender, RoutedEventArgs e)
        => TogglePreviewPlayback();

    private void TogglePreviewPlayback()
    {
        if (_isPreviewPlaying)
        {
            PausePreviewPlayback();
            return;
        }

        StartPreviewPlayback();
    }

    private async void OnPreviewHereClick(object sender, RoutedEventArgs e)
        => await PreviewHereAsync();

    private Task PreviewHereAsync()
    {
        PrepareForManualPreview(PlayheadSlider.Value * 1000.0);
        RequestStillPreview(PlayheadSlider.Value * 1000.0);
        return Task.CompletedTask;
    }

    private async void OnCopyCurrentFrameClick(object sender, RoutedEventArgs e)
        => await CopyCurrentFrameAsync();

    private async Task CopyCurrentFrameAsync()
    {
        PreviewFrameResult? previewFrame = _latestPreviewFrame;
        if (previewFrame is null)
        {
            ExportStatusText.Text = "Preview not ready yet. Generate a frame first.";
            return;
        }

        try
        {
            await CopyPreviewFrameToClipboardAsync(previewFrame);
            ExportStatusText.Text = "Copied current frame to clipboard.";
        }
        catch (Exception ex)
        {
            ExportStatusText.Text = $"Copy failed: {ex.Message}";
        }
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
    {
        ClearTypingBurstDismissedState();
        await ApplyTimelineEditAsync(doc => doc.Reset());
    }

    private async void OnSaveReusablePresetClick(object sender, RoutedEventArgs e)
        => await SaveReusablePresetAsync();

    private async Task SaveReusablePresetAsync()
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
        => UpdateReusablePreset();

    private void UpdateReusablePreset()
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
        => await DeleteReusablePresetAsync();

    private async Task DeleteReusablePresetAsync()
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
        => await ImportReusablePresetAsync();

    private async Task ImportReusablePresetAsync()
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
            var preview = _presetStore.PreviewImportFromFile(file.Path);
            ExportPresetSummary? conflictingPreset = _presetSummaries
                .FirstOrDefault(p => string.Equals(p.Name, preview.Document.Name, StringComparison.OrdinalIgnoreCase));

            ExportPresetDocument imported;
            string actionLabel;
            if (conflictingPreset is not null)
            {
                ReusablePresetImportResolution resolution = await PromptForReusablePresetImportResolutionAsync(conflictingPreset.Name);
                if (resolution == ReusablePresetImportResolution.Cancel)
                    return;

                if (resolution == ReusablePresetImportResolution.ReplaceExisting)
                {
                    imported = _presetStore.ReplaceFromImportPreview(conflictingPreset.PresetId, preview);
                    actionLabel = "Replaced";
                }
                else
                {
                    imported = _presetStore.ImportPreviewAsCopy(preview);
                    actionLabel = "Imported";
                }
            }
            else
            {
                imported = _presetStore.ImportPreviewAsCopy(preview);
                actionLabel = "Imported";
            }

            ApplyReusablePresetDocument(imported, BuildReusablePresetImportStatus(actionLabel, imported.Name, preview.Warnings));
            RequestStillPreview(PlayheadSlider.Value * 1000.0);
        }
        catch (Exception ex)
        {
            SetReusablePresetStatus($"Preset import failed: {ex.Message}");
            await ShowPresetImportErrorAsync(ex);
        }
    }

    private async void OnSelectBackgroundImageClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializePicker(picker);
        picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
        picker.FileTypeFilter.Add(".png");
        picker.FileTypeFilter.Add(".jpg");
        picker.FileTypeFilter.Add(".jpeg");
        picker.FileTypeFilter.Add(".bmp");
        picker.FileTypeFilter.Add(".webp");

        var file = await picker.PickSingleFileAsync();
        if (file is null)
            return;

        ApplyBackgroundImageSelection(file.Path, enableImageBackground: true);
    }

    private void OnClearBackgroundImageClick(object sender, RoutedEventArgs e)
        => ApplyBackgroundImageSelection(null, enableImageBackground: false);

    private async void OnSelectBackgroundMusicClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializePicker(picker);
        picker.SuggestedStartLocation = PickerLocationId.MusicLibrary;
        picker.FileTypeFilter.Add(".wav");
        picker.FileTypeFilter.Add(".mp3");
        picker.FileTypeFilter.Add(".m4a");
        picker.FileTypeFilter.Add(".aac");
        picker.FileTypeFilter.Add(".flac");
        picker.FileTypeFilter.Add(".ogg");

        var file = await picker.PickSingleFileAsync();
        if (file is null)
            return;

        ApplyBackgroundMusicSelection(file.Path);
    }

    private void OnClearBackgroundMusicClick(object sender, RoutedEventArgs e)
        => ApplyBackgroundMusicSelection(null);

    private async void OnSelectCustomCursorClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializePicker(picker);
        picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
        picker.FileTypeFilter.Add(".png");
        picker.FileTypeFilter.Add(".jpg");
        picker.FileTypeFilter.Add(".jpeg");
        picker.FileTypeFilter.Add(".bmp");
        picker.FileTypeFilter.Add(".webp");

        var file = await picker.PickSingleFileAsync();
        if (file is null)
            return;

        ApplyCustomCursorSelection(file.Path);
    }

    private void OnClearCustomCursorClick(object sender, RoutedEventArgs e)
        => ApplyCustomCursorSelection(null);

    private async void OnExportReusablePresetClick(object sender, RoutedEventArgs e)
        => await ExportReusablePresetAsync();

    private async Task ExportReusablePresetAsync()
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

        if (File.Exists(file.Path))
        {
            bool confirmed = await ConfirmOverwriteReusablePresetExportAsync(Path.GetFileName(file.Path));
            if (!confirmed)
                return;
        }

        try
        {
            var exported = _presetStore.ExportToFile(_selectedReusablePresetId, file.Path);
            SetReusablePresetStatus($"Exported preset \"{exported.Name}\" to file.");
        }
        catch (Exception ex)
        {
            SetReusablePresetStatus($"Preset export failed: {ex.Message}");
        }
    }

    private void OnOpenPresetFolderClick(object sender, RoutedEventArgs e)
        => OpenReusablePresetFolder();

    private void OpenReusablePresetFolder()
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
        bool canPreview = _sessionLoadError is null && _sessionData is not null && !_isExporting;
        bool canCopyFrame = _latestPreviewFrame is not null;
        bool hasSelectedPreset = _selectedReusablePresetId is not null;
        bool hasMainWindow = App.MainWindowInstance is not null;

        return
        [
            new CommandPaletteItem
            {
                Id = "preview.play-pause",
                Title = _isPreviewPlaying ? "Pause Preview" : "Play Preview",
                Subtitle = "Toggle preview playback for the current session.",
                Group = "Preview",
                Keywords = "preview play pause playback audio waveform",
                IsEnabled = canPreview,
                DisabledReason = BuildPreviewUnavailableReason(),
                ExecuteAsync = () =>
                {
                    TogglePreviewPlayback();
                    return Task.CompletedTask;
                },
            },
            new CommandPaletteItem
            {
                Id = "preview.here",
                Title = "Preview Here",
                Subtitle = "Render a still preview at the current playhead.",
                Group = "Preview",
                Keywords = "preview render frame current playhead",
                IsEnabled = canPreview,
                DisabledReason = BuildPreviewUnavailableReason(),
                ExecuteAsync = PreviewHereAsync,
            },
            new CommandPaletteItem
            {
                Id = "preview.copy-frame",
                Title = "Copy Current Frame",
                Subtitle = "Copy the latest rendered preview frame to the clipboard.",
                Group = "Preview",
                Keywords = "copy current frame image clipboard screenshot",
                IsEnabled = canCopyFrame,
                DisabledReason = canPreview
                    ? "Generate a preview frame first."
                    : BuildPreviewUnavailableReason(),
                ExecuteAsync = CopyCurrentFrameAsync,
            },
            new CommandPaletteItem
            {
                Id = "preset.save",
                Title = "Save Reusable Preset",
                Subtitle = "Create a reusable export preset from the current settings.",
                Group = "Presets",
                Keywords = "preset save reusable export settings",
                IsEnabled = true,
                DisabledReason = null,
                ExecuteAsync = SaveReusablePresetAsync,
            },
            new CommandPaletteItem
            {
                Id = "preset.update",
                Title = "Update Selected Preset",
                Subtitle = "Overwrite the selected reusable preset with the current settings.",
                Group = "Presets",
                Keywords = "preset update selected reusable export settings",
                IsEnabled = hasSelectedPreset && _isReusablePresetDirty,
                DisabledReason = !hasSelectedPreset
                    ? "Select a reusable preset first."
                    : "The selected preset already matches the current settings.",
                ExecuteAsync = () =>
                {
                    UpdateReusablePreset();
                    return Task.CompletedTask;
                },
            },
            new CommandPaletteItem
            {
                Id = "preset.delete",
                Title = "Delete Selected Preset",
                Subtitle = "Remove the selected reusable preset.",
                Group = "Presets",
                Keywords = "preset delete selected reusable export settings",
                IsEnabled = hasSelectedPreset,
                DisabledReason = hasSelectedPreset ? null : "Select a reusable preset first.",
                ExecuteAsync = DeleteReusablePresetAsync,
            },
            new CommandPaletteItem
            {
                Id = "preset.import",
                Title = "Import Preset",
                Subtitle = "Import a reusable preset from a JSON file.",
                Group = "Presets",
                Keywords = "preset import json reusable settings",
                IsEnabled = true,
                DisabledReason = null,
                ExecuteAsync = ImportReusablePresetAsync,
            },
            new CommandPaletteItem
            {
                Id = "preset.export",
                Title = "Export Selected Preset",
                Subtitle = "Write the selected reusable preset to a JSON file.",
                Group = "Presets",
                Keywords = "preset export json reusable settings",
                IsEnabled = hasSelectedPreset,
                DisabledReason = hasSelectedPreset ? null : "Select a reusable preset first.",
                ExecuteAsync = ExportReusablePresetAsync,
            },
            new CommandPaletteItem
            {
                Id = "preset.folder",
                Title = "Open Preset Folder",
                Subtitle = "Reveal the reusable preset directory in Explorer.",
                Group = "Presets",
                Keywords = "preset folder explorer reusable settings",
                IsEnabled = true,
                DisabledReason = null,
                ExecuteAsync = () =>
                {
                    OpenReusablePresetFolder();
                    return Task.CompletedTask;
                },
            },
            new CommandPaletteItem
            {
                Id = "app.show-main",
                Title = "Show Main Window",
                Subtitle = "Bring the main ScreenStudio window to the foreground.",
                Group = "Application",
                Keywords = "show main window restore shell tray",
                IsEnabled = hasMainWindow,
                DisabledReason = hasMainWindow ? null : "The main window is unavailable.",
                ExecuteAsync = () =>
                {
                    App.MainWindowInstance?.RestoreAndActivateFromShell();
                    return Task.CompletedTask;
                },
            },
        ];
    }

    private string BuildPreviewUnavailableReason()
    {
        if (_isExporting)
            return "Wait for the active export to finish.";

        if (!string.IsNullOrWhiteSpace(_sessionLoadError))
            return $"Session load failed: {_sessionLoadError}";

        return "The session preview is unavailable.";
    }

    // ── Preview generation ────────────────────────────────────────────────────

    private void RequestStillPreview(double? editedMs = null)
    {
        _pendingStillPreviewEditedMs = editedMs ?? (PlayheadSlider.Value * 1000.0);
        Interlocked.Increment(ref _stillPreviewRequestVersion);
        if (_previewStillRenderInFlight)
            return;

        _ = ProcessStillPreviewAsync();
    }

    private async Task ProcessStillPreviewAsync()
    {
        if (_previewStillRenderInFlight)
            return;

        _previewStillRenderInFlight = true;
        try
        {
            while (_pendingStillPreviewEditedMs.HasValue)
            {
                double targetEditedMs = _pendingStillPreviewEditedMs.Value;
                _pendingStillPreviewEditedMs = null;
                long requestVersion = Interlocked.Read(ref _stillPreviewRequestVersion);
                await GeneratePreviewAsync(targetEditedMs, requestVersion);
            }
        }
        finally
        {
            _previewStillRenderInFlight = false;
            if (_pendingStillPreviewEditedMs.HasValue)
                _ = ProcessStillPreviewAsync();
        }
    }

    private async Task GeneratePreviewAsync(double? editedMs = null, long? expectedRequestVersion = null)
    {
        long stateVersion = Interlocked.Read(ref _previewStateVersion);
        long requestVersion = expectedRequestVersion ?? Interlocked.Read(ref _stillPreviewRequestVersion);

        try
        {
            if (_sessionData is null)
                return;

            var settings = BuildPreviewSettings();
            double targetEditedMs = ClampEditedMs(
                editedMs ?? PlayheadSlider.Value * 1000.0,
                GetEditedDurationMs());

            PreviewFrameResult result = await Task.Run(() =>
                PreviewFrameRenderer.Render(_sessionData, settings, targetEditedMs));

            if (stateVersion != Interlocked.Read(ref _previewStateVersion))
                return;

            if (requestVersion != Interlocked.Read(ref _stillPreviewRequestVersion))
                return;

            await ApplyPreviewFrameAsync(result);
        }
        catch (Exception ex)
        {
            if (stateVersion != Interlocked.Read(ref _previewStateVersion))
                return;

            if (requestVersion != Interlocked.Read(ref _stillPreviewRequestVersion))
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
            string activeEncoderLabel = "export encoder";
            string currentStatusMessage = "Exporting...";

            var statusProgress = new Progress<ExportStatusUpdate>(update =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    activeEncoderLabel = update.ActiveEncoderLabel;
                    string stagePrefix = update.Stage switch
                    {
                        ExportPipelineStage.Decode => "Decode",
                        ExportPipelineStage.Composite => "Composite",
                        ExportPipelineStage.Encode => "Encode",
                        ExportPipelineStage.Finalize => "Finalize",
                        ExportPipelineStage.Completed => "Completed",
                        _ => "Setup",
                    };
                    string attemptSuffix = update.AttemptIndex > 1
                        ? $" Attempt {update.AttemptIndex}."
                        : string.Empty;
                    currentStatusMessage = $"{stagePrefix}: {update.Message}{attemptSuffix}";
                    ExportStatusText.Text = $"{currentStatusMessage} {ExportProgress.Value * 100:F0}%";
                });
            });

            var progress = new Progress<double>(p =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    ExportProgress.Value = p;
                    ExportStatusText.Text = $"{currentStatusMessage} {p * 100:F0}%";
                });
            });

            await pipeline.ExportAsync(
                _sessionDir, file.Path, settings, progress, statusProgress, _cts.Token);

            ExportStatusText.Text = $"Exported to: {file.Path} using {activeEncoderLabel}.";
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

    private ExportSettings BuildPreviewSettings()
    {
        ExportSettings settings = BuildSettings();
        if (IsCropPreviewEditModeActive())
        {
            settings.CropRegion ??= new CropRegionSettings();
            settings.CropRegion.Enabled = false;
        }

        return settings;
    }

    private void CaptureSettingsFromControls(bool trackPresetDirty)
    {
        NormalizeCropControls();
        NormalizeFocusRegionControls();
        NormalizeContentMaskControls();

        if (TryParseHexColor(BackgroundColorTextBox.Text, out uint backgroundColor))
            _currentSettings.BackgroundColor = backgroundColor;

        _currentSettings.BackgroundKind = BackgroundImageToggle.IsOn
            ? BackgroundKind.Image
            : BackgroundKind.ColorOrGradient;
        _currentSettings.BackgroundImagePath = string.IsNullOrWhiteSpace(BackgroundImagePathTextBox.Text)
            ? null
            : BackgroundImagePathTextBox.Text.Trim();
        _currentSettings.BackgroundImageFitMode = BackgroundImageFitCombo.SelectedIndex == 1
            ? BackgroundImageFitMode.Fit
            : BackgroundImageFitMode.Fill;
        _currentSettings.Padding = (int)PaddingSlider.Value;
        _currentSettings.CornerRadius = (float)CornerRadiusSlider.Value;
        _currentSettings.CursorScale = (float)CursorScaleSlider.Value;
        _currentSettings.CursorSmoothingEnabled = CursorSmoothingToggle.IsOn;
        _currentSettings.CustomCursorImagePath = string.IsNullOrWhiteSpace(CustomCursorImagePathTextBox.Text)
            ? null
            : CustomCursorImagePathTextBox.Text.Trim();
        _currentSettings.CustomCursorHotspot = (CustomCursorHotspotMode)CustomCursorHotspotCombo.SelectedIndex;
        _currentSettings.ZoomEnabled = ZoomToggle.IsOn;
        _currentSettings.ZoomLevel = (float)ZoomLevelSlider.Value;
        _currentSettings.ZoomAnimationStyle = (ZoomAnimationStyle)ZoomAnimationStyleCombo.SelectedIndex;
        _currentSettings.ZoomAnimationSpeedPreset = (ZoomAnimationSpeedPreset)ZoomAnimationSpeedCombo.SelectedIndex;
        _currentSettings.CropRegion ??= new CropRegionSettings();
        _currentSettings.CropRegion.Enabled = CropToggle.IsOn;
        _currentSettings.CropRegion.Left = (float)(CropLeftBox.Value / 100.0);
        _currentSettings.CropRegion.Top = (float)(CropTopBox.Value / 100.0);
        _currentSettings.CropRegion.Width = (float)(CropWidthBox.Value / 100.0);
        _currentSettings.CropRegion.Height = (float)(CropHeightBox.Value / 100.0);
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
        _currentSettings.ClickIndicatorStyle = (ClickIndicatorStyle)ClickIndicatorStyleCombo.SelectedIndex;
        _currentSettings.CursorIdleHideEnabled = CursorIdleHideToggle.IsOn;
        _currentSettings.MotionBlurEnabled = MotionBlurToggle.IsOn;
        _currentSettings.MotionBlurMode = (MotionBlurMode)MotionBlurModeCombo.SelectedIndex;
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
        _currentSettings.WebcamCropZoom = (float)(WebcamFramingSlider.Value / 100.0);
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
        _currentSettings.BackgroundMusicEnabled = BackgroundMusicToggle.IsOn;
        _currentSettings.BackgroundMusicPath = string.IsNullOrWhiteSpace(BackgroundMusicPathTextBox.Text)
            ? null
            : BackgroundMusicPathTextBox.Text.Trim();
        _currentSettings.BackgroundMusicGain = (float)(BackgroundMusicGainSlider.Value / 100.0);
        _currentSettings.ClickSoundsEnabled = ClickSoundsToggle.IsOn;
        _currentSettings.ClickSoundGain = (float)(ClickSoundGainSlider.Value / 100.0);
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
            if (TryGetSelectedOutputDimensions(out OutputDimensions dimensions))
            {
                _currentSettings.OutputWidth = dimensions.Width;
                _currentSettings.OutputHeight = dimensions.Height;
            }
            else
            {
                _currentSettings.OutputWidth = 0;
                _currentSettings.OutputHeight = 0;
            }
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
            BackgroundColorTextBox.Text = FormatHexColor(_currentSettings.BackgroundColor);
            BackgroundImageToggle.IsOn = _currentSettings.BackgroundKind == BackgroundKind.Image;
            BackgroundImagePathTextBox.Text = _currentSettings.BackgroundImagePath ?? string.Empty;
            BackgroundImageFitCombo.SelectedIndex = _currentSettings.BackgroundImageFitMode == BackgroundImageFitMode.Fit ? 1 : 0;
            PaddingSlider.Value = _currentSettings.Padding;
            CornerRadiusSlider.Value = _currentSettings.CornerRadius;
            CursorScaleSlider.Value = Math.Clamp(_currentSettings.CursorScale, CursorScaleSlider.Minimum, CursorScaleSlider.Maximum);
            CursorSmoothingToggle.IsOn = _currentSettings.CursorSmoothingEnabled;
            CustomCursorImagePathTextBox.Text = _currentSettings.CustomCursorImagePath ?? string.Empty;
            CustomCursorHotspotCombo.SelectedIndex = (int)_currentSettings.CustomCursorHotspot;
            ZoomToggle.IsOn = _currentSettings.ZoomEnabled;
            ZoomLevelSlider.Value = _currentSettings.ZoomLevel;
            ZoomAnimationStyleCombo.SelectedIndex = (int)_currentSettings.ZoomAnimationStyle;
            ZoomAnimationSpeedCombo.SelectedIndex = (int)_currentSettings.ZoomAnimationSpeedPreset;
            _currentSettings.CropRegion ??= new CropRegionSettings();
            _currentSettings.FocusRegion ??= new FocusRegionSettings();
            _currentSettings.ContentMask ??= new ContentMaskSettings();
            CropToggle.IsOn = _currentSettings.CropRegion.Enabled;
            CropLeftBox.Value = SanitizeNumberBoxValue(_currentSettings.CropRegion.Left * 100.0, 0.0, CropLeftBox.Minimum, CropLeftBox.Maximum);
            CropTopBox.Value = SanitizeNumberBoxValue(_currentSettings.CropRegion.Top * 100.0, 0.0, CropTopBox.Minimum, CropTopBox.Maximum);
            CropWidthBox.Value = SanitizeNumberBoxValue(_currentSettings.CropRegion.Width * 100.0, 100.0, CropWidthBox.Minimum, CropWidthBox.Maximum);
            CropHeightBox.Value = SanitizeNumberBoxValue(_currentSettings.CropRegion.Height * 100.0, 100.0, CropHeightBox.Minimum, CropHeightBox.Maximum);
            CropEditOverlayToggle.IsChecked = true;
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
            ClickIndicatorStyleCombo.SelectedIndex = (int)_currentSettings.ClickIndicatorStyle;
            CursorIdleHideToggle.IsOn = _currentSettings.CursorIdleHideEnabled;
            MotionBlurToggle.IsOn = _currentSettings.MotionBlurEnabled;
            MotionBlurModeCombo.SelectedIndex = (int)_currentSettings.MotionBlurMode;
            MotionBlurIntensitySlider.Value = _currentSettings.MotionBlurIntensity;
            KeyboardHudToggle.IsOn = _currentSettings.KeyboardHudEnabled;
            KeyboardHudDurationSlider.Value = _currentSettings.KeyboardHudDurationMs;
            WebcamPipToggle.IsOn = _currentSettings.WebcamPipEnabled;
            WebcamReactiveToggle.IsOn = _currentSettings.WebcamReactivePipEnabled;
            WebcamShapeCombo.SelectedIndex = _currentSettings.WebcamShape == WebcamShape.Circle ? 0 : 1;
            WebcamPositionCombo.SelectedIndex = (int)_currentSettings.WebcamPosition;
            WebcamSizeSlider.Value = Math.Clamp(_currentSettings.WebcamSizePercent * 100.0, WebcamSizeSlider.Minimum, WebcamSizeSlider.Maximum);
            WebcamFramingSlider.Value = Math.Clamp(_currentSettings.WebcamCropZoom * 100.0, WebcamFramingSlider.Minimum, WebcamFramingSlider.Maximum);
            PlatformPresetCombo.SelectedIndex = (int)_currentSettings.PlatformExportPreset;
            LayoutCombo.SelectedIndex = (int)_currentSettings.OutputLayoutPreset;
            SyncOutputSizeControlsFromCurrentSettings();
            FormatCombo.SelectedIndex = _currentSettings.OutputFormat == ExportFormat.Gif ? 1 : 0;
            GifFpsSlider.Value = Math.Clamp(_currentSettings.Gif?.Fps ?? 12, GifFpsSlider.Minimum, GifFpsSlider.Maximum);
            GifWidthSlider.Value = Math.Clamp(_currentSettings.Gif?.MaxWidth ?? 640, GifWidthSlider.Minimum, GifWidthSlider.Maximum);
            BitrateSlider.Value = Math.Clamp(_currentSettings.OutputBitrateMbps, BitrateSlider.Minimum, BitrateSlider.Maximum);
            SystemAudioToggle.IsOn = _currentSettings.SystemAudioEnabled;
            MicrophoneAudioToggle.IsOn = _currentSettings.MicrophoneAudioEnabled;
            SystemAudioGainSlider.Value = Math.Clamp(_currentSettings.SystemAudioGain * 100.0, SystemAudioGainSlider.Minimum, SystemAudioGainSlider.Maximum);
            MicrophoneAudioGainSlider.Value = Math.Clamp(_currentSettings.MicrophoneAudioGain * 100.0, MicrophoneAudioGainSlider.Minimum, MicrophoneAudioGainSlider.Maximum);
            BackgroundMusicToggle.IsOn = _currentSettings.BackgroundMusicEnabled;
            BackgroundMusicPathTextBox.Text = _currentSettings.BackgroundMusicPath ?? string.Empty;
            BackgroundMusicGainSlider.Value = Math.Clamp(_currentSettings.BackgroundMusicGain * 100.0, BackgroundMusicGainSlider.Minimum, BackgroundMusicGainSlider.Maximum);
            ClickSoundsToggle.IsOn = _currentSettings.ClickSoundsEnabled;
            ClickSoundGainSlider.Value = Math.Clamp(_currentSettings.ClickSoundGain * 100.0, ClickSoundGainSlider.Minimum, ClickSoundGainSlider.Maximum);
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
            double editedDurationMs = TimelineValidator.Compile(updated).EditedDurationMs;
            updated.Save(_sessionDir);
            _sessionData.TimelineEdits = updated;
            _sessionData.ManualZoom = ManualZoomValidator.Normalize(new ManualZoomDocument
            {
                SchemaVersion = _sessionData.ManualZoom.SchemaVersion,
                SourceDurationMs = _sessionData.ManualZoom.SourceDurationMs,
                EditedDurationMs = editedDurationMs,
                Regions = [.. _sessionData.ManualZoom.Regions],
            });
            _sessionData.ManualZoom.Save(_sessionDir);
            _sessionData.WebcamLayout = WebcamLayoutEditOperations.RebaseEditedDuration(_sessionData.WebcamLayout, editedDurationMs);
            _sessionData.WebcamLayout.Save(_sessionDir);
            _sessionData.CursorVisibility = CursorVisibilityEditOperations.RebaseEditedDuration(_sessionData.CursorVisibility, editedDurationMs);
            _sessionData.CursorVisibility.Save(_sessionDir);
            _sessionData.SegmentVolume = SegmentVolumeEditOperations.RebaseEditedDuration(_sessionData.SegmentVolume, editedDurationMs);
            _sessionData.SegmentVolume.Save(_sessionDir);
            InvalidatePreviewPlaybackSession();
            RefreshTimelineUi();
            RefreshManualZoomUi();
            RefreshWebcamLayoutUi();
            RefreshCursorVisibilityUi();
            RefreshSegmentVolumeUi();
            RequestStillPreview(PlayheadSlider.Value * 1000.0);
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

        RefreshTypingBurstSuggestionUi();
        RefreshManualZoomUi();
        RefreshWebcamLayoutUi();
        RefreshCursorVisibilityUi();
        RefreshSegmentVolumeUi();
    }

    private void RefreshTypingBurstSuggestionUi()
    {
        if (_sessionData is null)
            return;

        if (!_sessionData.Metadata.KeyboardTypingTelemetryCaptured)
        {
            _typingBurstSuggestions = Array.Empty<TypingBurstSuggestion>();
            _visibleTypingBurstSuggestions = Array.Empty<TypingBurstSuggestionListItem>();
            _selectedTypingBurstSuggestionKey = null;
            TypingBurstSuggestionList.ItemsSource = null;
            TypingBurstSuggestionList.Visibility = Visibility.Collapsed;
            TypingBurstSuggestionSelectionPanel.Visibility = Visibility.Collapsed;
            TypingBurstSuggestionSummaryText.Text = "Typing burst suggestions are unavailable for recordings captured before Phase 11A telemetry.";
            TypingBurstSuggestionSelectedTitleText.Text = "Selected suggestion";
            TypingBurstSuggestionDetailText.Text = string.Empty;
            JumpToTypingSuggestionButton.IsEnabled = false;
            ApplyTypingSuggestionButton.IsEnabled = false;
            DismissTypingSuggestionButton.IsEnabled = false;
            return;
        }

        _typingBurstSuggestions = TypingBurstSuggestionEngine.Detect(
            _sessionData.KeyboardEvents,
            _sessionData.ClickEvents,
            _sessionData.TimelineEdits,
            _sessionData.Metadata);

        TypingBurstSuggestionReviewKey? previousSelectionKey = _selectedTypingBurstSuggestionKey;
        bool previousSelectionMissing = previousSelectionKey.HasValue
            && _typingBurstSuggestions.All(suggestion =>
                TypingBurstSuggestionReviewOperations.CreateReviewKey(suggestion) != previousSelectionKey.Value);

        _visibleTypingBurstSuggestions = _typingBurstSuggestions
            .Select(static suggestion => new TypingBurstSuggestionListItem(suggestion))
            .Where(item => !_dismissedTypingBurstSuggestionKeys.Contains(item.ReviewKey))
            .ToArray();

        if (_typingBurstSuggestions.Count == 0)
        {
            TypingBurstSuggestionSummaryText.Text = "No suggested speed-up regions were found from recorded keyboard activity.";
            _selectedTypingBurstSuggestionKey = null;
            _visibleTypingBurstSuggestions = Array.Empty<TypingBurstSuggestionListItem>();
            _isTypingBurstSuggestionSelectionUpdating = true;
            try
            {
                TypingBurstSuggestionList.ItemsSource = null;
                TypingBurstSuggestionList.SelectedItem = null;
            }
            finally
            {
                _isTypingBurstSuggestionSelectionUpdating = false;
            }

            TypingBurstSuggestionList.Visibility = Visibility.Collapsed;
            TypingBurstSuggestionSelectionPanel.Visibility = Visibility.Collapsed;
            TypingBurstSuggestionSelectedTitleText.Text = "Selected suggestion";
            TypingBurstSuggestionDetailText.Text = string.Empty;
            JumpToTypingSuggestionButton.IsEnabled = false;
            ApplyTypingSuggestionButton.IsEnabled = false;
            DismissTypingSuggestionButton.IsEnabled = false;
            return;
        }

        if (_visibleTypingBurstSuggestions.Count == 0)
        {
            TypingBurstSuggestionSummaryText.Text = "No remaining suggestions in this review session.";
            _selectedTypingBurstSuggestionKey = null;
            _isTypingBurstSuggestionSelectionUpdating = true;
            try
            {
                TypingBurstSuggestionList.ItemsSource = null;
                TypingBurstSuggestionList.SelectedItem = null;
            }
            finally
            {
                _isTypingBurstSuggestionSelectionUpdating = false;
            }

            TypingBurstSuggestionList.Visibility = Visibility.Collapsed;
            TypingBurstSuggestionSelectionPanel.Visibility = Visibility.Collapsed;
            TypingBurstSuggestionSelectedTitleText.Text = "Selected suggestion";
            TypingBurstSuggestionDetailText.Text = string.Empty;
            JumpToTypingSuggestionButton.IsEnabled = false;
            ApplyTypingSuggestionButton.IsEnabled = false;
            DismissTypingSuggestionButton.IsEnabled = false;
            return;
        }

        string summaryText = $"{_visibleTypingBurstSuggestions.Count} typing suggestion(s) ready for review.";
        if (_visibleTypingBurstSuggestions.Count != _typingBurstSuggestions.Count)
        {
            int dismissedCount = _typingBurstSuggestions.Count - _visibleTypingBurstSuggestions.Count;
            summaryText += $" {dismissedCount} dismissed in this export session.";
        }

        if (previousSelectionMissing)
        {
            summaryText += " Suggestion changed after timeline edits; review list refreshed.";
        }

        TypingBurstSuggestionSummaryText.Text = summaryText;
        TypingBurstSuggestionList.Visibility = Visibility.Visible;

        TypingBurstSuggestionListItem selectedItem = ResolveTypingBurstSuggestionSelection(previousSelectionKey);
        _selectedTypingBurstSuggestionKey = selectedItem.ReviewKey;

        _isTypingBurstSuggestionSelectionUpdating = true;
        try
        {
            TypingBurstSuggestionList.ItemsSource = _visibleTypingBurstSuggestions;
            TypingBurstSuggestionList.SelectedItem = selectedItem;
        }
        finally
        {
            _isTypingBurstSuggestionSelectionUpdating = false;
        }

        UpdateTypingBurstSuggestionSelectionUi(selectedItem);
    }

    private TypingBurstSuggestionListItem ResolveTypingBurstSuggestionSelection(TypingBurstSuggestionReviewKey? preferredKey)
    {
        if (preferredKey.HasValue)
        {
            TypingBurstSuggestionListItem? preservedSelection = _visibleTypingBurstSuggestions
                .FirstOrDefault(item => item.ReviewKey == preferredKey.Value);
            if (preservedSelection is not null)
            {
                return preservedSelection;
            }
        }

        return _visibleTypingBurstSuggestions[0];
    }

    private void ClearTypingBurstDismissedState()
    {
        _dismissedTypingBurstSuggestionKeys.Clear();
        _selectedTypingBurstSuggestionKey = null;
    }

    private TypingBurstSuggestionListItem? TryGetSelectedTypingBurstSuggestionItem()
    {
        if (TypingBurstSuggestionList.SelectedItem is TypingBurstSuggestionListItem selectedItem)
            return selectedItem;

        if (_selectedTypingBurstSuggestionKey.HasValue)
        {
            return _visibleTypingBurstSuggestions
                .FirstOrDefault(item => item.ReviewKey == _selectedTypingBurstSuggestionKey.Value);
        }

        return null;
    }

    private bool TryResolveTypingBurstSuggestion(
        TypingBurstSuggestionListItem item,
        out TypingBurstSuggestionResolution resolution)
    {
        if (_sessionData is null)
        {
            resolution = default;
            return false;
        }

        resolution = TypingBurstSuggestionReviewOperations.Resolve(item.Suggestion, _sessionData.TimelineEdits);
        return true;
    }

    private TypingBurstSuggestionReviewKey? GetAdjacentTypingBurstSuggestionKey(TypingBurstSuggestionReviewKey currentKey)
    {
        if (_visibleTypingBurstSuggestions.Count == 0)
            return null;

        int currentIndex = -1;
        for (int i = 0; i < _visibleTypingBurstSuggestions.Count; i++)
        {
            if (_visibleTypingBurstSuggestions[i].ReviewKey == currentKey)
            {
                currentIndex = i;
                break;
            }
        }

        if (currentIndex < 0)
            return null;

        if (currentIndex + 1 < _visibleTypingBurstSuggestions.Count)
            return _visibleTypingBurstSuggestions[currentIndex + 1].ReviewKey;

        if (currentIndex - 1 >= 0)
            return _visibleTypingBurstSuggestions[currentIndex - 1].ReviewKey;

        return null;
    }

    private void UpdateTypingBurstSuggestionSelectionUi(TypingBurstSuggestionListItem? selectedItem)
    {
        if (selectedItem is null)
        {
            _selectedTypingBurstSuggestionKey = null;
            TypingBurstSuggestionSelectionPanel.Visibility = Visibility.Collapsed;
            TypingBurstSuggestionSelectedTitleText.Text = "Selected suggestion";
            TypingBurstSuggestionDetailText.Text = string.Empty;
            JumpToTypingSuggestionButton.IsEnabled = false;
            ApplyTypingSuggestionButton.IsEnabled = false;
            DismissTypingSuggestionButton.IsEnabled = false;
            return;
        }

        _selectedTypingBurstSuggestionKey = selectedItem.ReviewKey;
        TypingBurstSuggestionSelectionPanel.Visibility = Visibility.Visible;
        TypingBurstSuggestionSelectedTitleText.Text =
            $"Selected suggestion: {selectedItem.Suggestion.EditedStartMs / 1000.0:F2}s-{selectedItem.Suggestion.EditedEndMs / 1000.0:F2}s";

        if (!TryResolveTypingBurstSuggestion(selectedItem, out TypingBurstSuggestionResolution resolution))
        {
            TypingBurstSuggestionDetailText.Text = "Suggestion review is unavailable because the session is no longer loaded.";
            JumpToTypingSuggestionButton.IsEnabled = false;
            ApplyTypingSuggestionButton.IsEnabled = false;
            DismissTypingSuggestionButton.IsEnabled = false;
            return;
        }

        string durationLine = resolution.IsApplicable && resolution.EditedStartMs.HasValue && resolution.EditedEndMs.HasValue
            ? $"Edited range: {resolution.EditedStartMs.Value / 1000.0:F2}s-{resolution.EditedEndMs.Value / 1000.0:F2}s ({(resolution.EditedEndMs.Value - resolution.EditedStartMs.Value) / 1000.0:F2}s)"
            : $"Source range: {selectedItem.Suggestion.SourceStartMs / 1000.0:F2}s-{selectedItem.Suggestion.SourceEndMs / 1000.0:F2}s ({selectedItem.Suggestion.SourceDurationMs / 1000.0:F2}s)";

        string stateLine = resolution.Applicability switch
        {
            TypingBurstSuggestionApplicability.Applicable => "State: ready to apply",
            TypingBurstSuggestionApplicability.MissingFromTimeline => "State: stale after timeline edits (source span is no longer fully present)",
            TypingBurstSuggestionApplicability.SplitByTimelineEdit => "State: stale after timeline edits (source span is split across segments)",
            TypingBurstSuggestionApplicability.AlreadySpeedAdjusted => "State: stale after timeline edits (region already has a speed change)",
            _ => "State: unavailable",
        };

        TypingBurstSuggestionDetailText.Text = string.Join(
            Environment.NewLine,
            durationLine,
            $"Suggested speed: {selectedItem.Suggestion.SuggestedSpeedFactor:F1}x",
            $"Key count: {selectedItem.Suggestion.KeyCount}",
            $"Key density: {selectedItem.Suggestion.KeysPerSecond:F1} keys/s",
            stateLine);

        JumpToTypingSuggestionButton.IsEnabled = resolution.IsApplicable;
        ApplyTypingSuggestionButton.IsEnabled = resolution.IsApplicable;
        DismissTypingSuggestionButton.IsEnabled = true;
    }

    private void ApplyTypingBurstSuggestionResolutionToTimelineControls(TypingBurstSuggestionResolution resolution)
    {
        if (!resolution.IsApplicable || !resolution.EditedStartMs.HasValue || !resolution.EditedEndMs.HasValue)
            return;

        double durationSeconds = GetEditedDurationSeconds();
        double startSeconds = resolution.EditedStartMs.Value / 1000.0;
        double endSeconds = resolution.EditedEndMs.Value / 1000.0;

        _timelineUiUpdating = true;
        try
        {
            PlayheadSlider.Value = ClampSeconds(startSeconds, PlayheadSlider.Maximum);
            PlayheadValueText.Text = $"Playhead: {PlayheadSlider.Value:F2}s";
            SelectionStartBox.Value = ClampSeconds(startSeconds, durationSeconds);
            SelectionEndBox.Value = ClampSeconds(endSeconds, durationSeconds);
        }
        finally
        {
            _timelineUiUpdating = false;
        }
    }

    private void OnTypingBurstSuggestionSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isTypingBurstSuggestionSelectionUpdating)
            return;

        TypingBurstSuggestionListItem? selectedItem = TypingBurstSuggestionList.SelectedItem as TypingBurstSuggestionListItem;
        _selectedTypingBurstSuggestionKey = selectedItem?.ReviewKey;
        UpdateTypingBurstSuggestionSelectionUi(selectedItem);
    }

    private void OnJumpToTypingSuggestionClick(object sender, RoutedEventArgs e)
    {
        TypingBurstSuggestionListItem? selectedItem = TryGetSelectedTypingBurstSuggestionItem();
        if (selectedItem is null || !TryResolveTypingBurstSuggestion(selectedItem, out TypingBurstSuggestionResolution resolution))
            return;

        if (!resolution.IsApplicable || !resolution.EditedStartMs.HasValue)
        {
            RefreshTypingBurstSuggestionUi();
            ExportStatusText.Text = "Suggestion changed after timeline edits; review list refreshed.";
            return;
        }

        PrepareForManualPreview(resolution.EditedStartMs.Value);
        ApplyTypingBurstSuggestionResolutionToTimelineControls(resolution);
        RequestStillPreview(resolution.EditedStartMs.Value);
    }

    private async void OnApplyTypingSuggestionClick(object sender, RoutedEventArgs e)
    {
        TypingBurstSuggestionListItem? selectedItem = TryGetSelectedTypingBurstSuggestionItem();
        if (selectedItem is null || !TryResolveTypingBurstSuggestion(selectedItem, out TypingBurstSuggestionResolution resolution))
            return;

        if (!resolution.IsApplicable || !resolution.EditedStartMs.HasValue || !resolution.EditedEndMs.HasValue)
        {
            RefreshTypingBurstSuggestionUi();
            ExportStatusText.Text = "Suggestion changed after timeline edits; review list refreshed.";
            return;
        }

        _selectedTypingBurstSuggestionKey = GetAdjacentTypingBurstSuggestionKey(selectedItem.ReviewKey);
        await ApplyTimelineEditAsync(doc => doc.ApplySpeed(
            resolution.EditedStartMs.Value,
            resolution.EditedEndMs.Value,
            selectedItem.Suggestion.SuggestedSpeedFactor));

        if (_sessionData is not null)
        {
            ExportStatusText.Text =
                $"Applied typing suggestion at {resolution.EditedStartMs.Value / 1000.0:F2}s-{resolution.EditedEndMs.Value / 1000.0:F2}s.";
        }
    }

    private void OnDismissTypingSuggestionClick(object sender, RoutedEventArgs e)
    {
        TypingBurstSuggestionListItem? selectedItem = TryGetSelectedTypingBurstSuggestionItem();
        if (selectedItem is null)
            return;

        _dismissedTypingBurstSuggestionKeys.Add(selectedItem.ReviewKey);
        _selectedTypingBurstSuggestionKey = GetAdjacentTypingBurstSuggestionKey(selectedItem.ReviewKey);
        RefreshTypingBurstSuggestionUi();
        ExportStatusText.Text = "Typing suggestion dismissed for this review session.";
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

        // Drive preview playback from the monotonic UI stopwatch so resumed-session
        // audio seam issues cannot pin the visual playhead on a stale frame.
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

    private async void StartPreviewPlayback()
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

        ExportSettings settingsSnapshot = BuildPreviewSettings();
        CompiledTimeline timeline = TimelineValidator.Compile(_sessionData.TimelineEdits);
        long playbackRequestVersion = Interlocked.Increment(ref _previewPlaybackRequestVersion);
        DisposePreviewAudioSession();

        PreviewAudioMixAsset? previewAudioAsset = null;
        string? previewAudioWarning = null;
        try
        {
            previewAudioAsset = await PreviewAudioMixCache.GetOrCreateAsync(
                _sessionData,
                timeline,
                settingsSnapshot);
        }
        catch (Exception ex)
        {
            previewAudioWarning = $"Preview audio unavailable: {ex.Message}";
            Debug.WriteLine($"[ExportWindow] {previewAudioWarning}");
        }

        if (playbackRequestVersion != Interlocked.Read(ref _previewPlaybackRequestVersion) || _sessionData is null)
            return;

        if (previewAudioAsset is not null)
        {
            try
            {
                _previewAudioSession = new PreviewAudioSession(previewAudioAsset, startEditedMs);
            }
            catch (Exception ex)
            {
                previewAudioWarning = $"Preview audio unavailable: {ex.Message}";
                Debug.WriteLine($"[ExportWindow] {previewAudioWarning}");
                DisposePreviewAudioSession();
            }
        }

        _previewPlaybackSettingsSnapshot = settingsSnapshot;
        _playbackStartEditedMs = startEditedMs;
        _pendingPlaybackEditedMs = null;
        _previewPlaybackClock.Restart();
        _previewPlaybackTimer.Start();
        _isPreviewPlaying = true;
        UpdatePlaybackUiState();
        RequestPlaybackFrame(startEditedMs);

        if (!string.IsNullOrWhiteSpace(previewAudioWarning))
        {
            ExportStatusText.Text = previewAudioWarning;
        }
        else if (previewAudioAsset?.Warnings.Count > 0)
        {
            ExportStatusText.Text = string.Join(" ", previewAudioAsset.Warnings);
        }
    }

    private void PausePreviewPlayback()
    {
        Interlocked.Increment(ref _previewPlaybackRequestVersion);

        if (!_isPreviewPlaying && !_previewPlaybackTimer.IsEnabled)
        {
            DisposePreviewAudioSession();
            return;
        }

        _previewPlaybackTimer.Stop();
        _previewPlaybackClock.Reset();
        _pendingPlaybackEditedMs = null;
        _isPreviewPlaying = false;
        DisposePreviewAudioSession();
        UpdatePlaybackUiState();
    }

    private void UpdatePlaybackUiState()
    {
        PlayPauseButton.Content = _isPreviewPlaying ? "Pause" : "Play";
        RefreshCommandPaletteIfOpen();
    }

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

        Interlocked.Increment(ref _previewPlaybackRequestVersion);
        DisposePreviewAudioSession();
        _pendingPlaybackEditedMs = null;
        Interlocked.Increment(ref _previewStateVersion);
    }

    private async Task ApplyPreviewFrameAsync(PreviewFrameResult result)
    {
        _latestPreviewFrame = new PreviewFrameResult(result.Pixels.ToArray(), result.Width, result.Height);

        using var bitmap = new SoftwareBitmap(
            BitmapPixelFormat.Bgra8,
            result.Width,
            result.Height,
            BitmapAlphaMode.Premultiplied);
        bitmap.CopyFromBuffer(result.Pixels.AsBuffer());

        await _previewBitmapSource.SetBitmapAsync(bitmap);
        PreviewImage.Source = _previewBitmapSource;
        PreviewImage.Visibility = Visibility.Visible;
        PreviewPlaceholder.Visibility = Visibility.Collapsed;
        UpdateManualZoomOverlay();
        UpdateCropOverlay();
    }

    private static async Task CopyPreviewFrameToClipboardAsync(PreviewFrameResult result)
    {
        using var bitmap = new SoftwareBitmap(
            BitmapPixelFormat.Bgra8,
            result.Width,
            result.Height,
            BitmapAlphaMode.Premultiplied);
        bitmap.CopyFromBuffer(result.Pixels.AsBuffer());

        var stream = new InMemoryRandomAccessStream();
        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();
        stream.Seek(0);

        var dataPackage = new DataPackage
        {
            RequestedOperation = DataPackageOperation.Copy
        };
        dataPackage.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
        Clipboard.SetContent(dataPackage);
        Clipboard.Flush();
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
        bool hasSystemAudio = (_sessionData?.SystemAudioPath is not null)
            || (_sessionData?.Spans.Any(span => span.SystemAudioPath is not null) == true);
        bool hasMicAudio = (_sessionData?.MicAudioPath is not null)
            || (_sessionData?.Spans.Any(span => span.MicrophoneAudioPath is not null) == true);
        bool hasImportedPrimaryAudio = _sessionData?.Metadata.ImportedPrimaryAudioAvailable == true;
        bool hasPrimaryAudioControl = hasSystemAudio || hasImportedPrimaryAudio;

        bool previousSyncState = _isSyncingSettingsUi;
        _isSyncingSettingsUi = true;
        try
        {
            SystemAudioToggle.IsEnabled = hasPrimaryAudioControl;
            SystemAudioToggle.IsOn = hasPrimaryAudioControl ? SystemAudioToggle.IsOn : false;
            SystemAudioLabel.Text = hasSystemAudio
                ? "System Audio"
                : hasImportedPrimaryAudio
                    ? "Video Audio"
                    : "System Audio (not recorded)";
            SystemAudioGainSlider.IsEnabled = hasPrimaryAudioControl;

            MicrophoneAudioToggle.IsEnabled = hasMicAudio;
            MicrophoneAudioToggle.IsOn = hasMicAudio ? MicrophoneAudioToggle.IsOn : false;
            MicrophoneAudioLabel.Text = hasMicAudio ? "Microphone" : "Microphone (not recorded)";
            MicrophoneAudioGainSlider.IsEnabled = hasMicAudio;

            BackgroundMusicToggle.IsEnabled = true;
            BackgroundMusicGainSlider.IsEnabled = BackgroundMusicToggle.IsOn;
            ClickSoundsToggle.IsEnabled = true;
            ClickSoundGainSlider.IsEnabled = ClickSoundsToggle.IsOn;
        }
        finally
        {
            _isSyncingSettingsUi = previousSyncState;
        }

        RefreshAudioWaveformUi();
    }

    private void RefreshAudioWaveformUi()
    {
        if (!_ready)
            return;

        AudioWaveformLaneHost.Children.Clear();

        if (_sessionData is null)
        {
            AudioWaveformSection.Visibility = Visibility.Collapsed;
            return;
        }

        AudioWaveformSection.Visibility = Visibility.Visible;
        AudioWaveformSummaryText.Text = "Loading waveform preview...";

        ExportSettings settings = BuildSettings();
        CompiledTimeline timeline = TimelineValidator.Compile(_sessionData.TimelineEdits);
        AudioExportPlan audioPlan = AudioExportPlanBuilder.Build(_sessionData, timeline, settings);
        AudioExportInput[] waveformInputs = audioPlan.Inputs
            .Where(ShouldRenderWaveformForInput)
            .ToArray();

        if (waveformInputs.Length == 0)
        {
            AudioWaveformSummaryText.Text = audioPlan.HasAudio
                ? "Current preview audio has no source-track waveforms to display."
                : "This session has no audible audio enabled for preview.";
            return;
        }

        long refreshVersion = Interlocked.Increment(ref _audioWaveformRefreshVersion);
        _ = LoadAudioWaveformsAsync(_sessionData, timeline, waveformInputs, refreshVersion);
    }

    private async Task LoadAudioWaveformsAsync(
        RecordingSessionData sessionData,
        CompiledTimeline timeline,
        IReadOnlyList<AudioExportInput> waveformInputs,
        long refreshVersion)
    {
        var lanes = new List<AudioWaveformLaneModel>();
        var warnings = new List<string>();

        foreach (AudioExportInput input in waveformInputs)
        {
            try
            {
                WaveformEnvelope envelope = await WaveformEnvelopeCache.GetOrCreateAsync(sessionData.SessionDir, input.Path);
                float[] projected = WaveformProjectionBuilder.ProjectSourceTimelineEnvelope(
                    envelope,
                    timeline,
                    input.OffsetMs,
                    input.SegmentVolumeRanges,
                    128);

                lanes.Add(new AudioWaveformLaneModel(
                    GetWaveformLaneTitle(input),
                    System.IO.Path.GetFileName(input.Path),
                    projected));
            }
            catch (Exception ex)
            {
                warnings.Add($"{GetWaveformLaneTitle(input)} waveform unavailable: {ex.Message}");
                Debug.WriteLine($"[ExportWindow] Failed to build waveform for '{input.Path}': {ex.Message}");
            }
        }

        await EnqueueOnUiThreadAsync(() =>
        {
            if (refreshVersion != Interlocked.Read(ref _audioWaveformRefreshVersion))
                return;

            RenderAudioWaveformLanes(lanes, warnings, waveformInputs.Count);
        });
    }

    private void RenderAudioWaveformLanes(
        IReadOnlyList<AudioWaveformLaneModel> lanes,
        IReadOnlyList<string> warnings,
        int requestedLaneCount)
    {
        AudioWaveformLaneHost.Children.Clear();

        if (lanes.Count == 0)
        {
            AudioWaveformSummaryText.Text = warnings.Count > 0
                ? string.Join(" ", warnings)
                : "Waveform preview unavailable.";
            return;
        }

        AudioWaveformSummaryText.Text = warnings.Count == 0
            ? $"Showing {lanes.Count} source waveform lane(s) mapped onto the edited timeline."
            : $"Showing {lanes.Count} of {requestedLaneCount} waveform lane(s). {string.Join(" ", warnings)}";

        foreach (AudioWaveformLaneModel lane in lanes)
            AudioWaveformLaneHost.Children.Add(CreateWaveformLaneElement(lane));
    }

    private UIElement CreateWaveformLaneElement(AudioWaveformLaneModel lane)
    {
        var stack = new StackPanel
        {
            Spacing = 4,
        };

        stack.Children.Add(new TextBlock
        {
            Text = $"{lane.Title} · {lane.SourceName}",
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
        });

        var border = new Border
        {
            Padding = new Thickness(8, 6, 8, 6),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            Background = (Brush)Application.Current.Resources["LayerOnAcrylicFillColorDefaultBrush"],
        };

        var grid = new Grid
        {
            Height = 40,
        };

        for (int index = 0; index < lane.Peaks.Length; index++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());

            var bar = new Rectangle
            {
                Width = double.NaN,
                VerticalAlignment = VerticalAlignment.Bottom,
                RadiusX = 1,
                RadiusY = 1,
                MinHeight = 2,
                Height = 2 + (Math.Clamp(lane.Peaks[index], 0, 1) * 30),
                Margin = new Thickness(index == 0 ? 0 : 1, 0, 0, 0),
                Fill = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0x6D, 0xC2, 0xFF)),
            };

            Grid.SetColumn(bar, index);
            grid.Children.Add(bar);
        }

        border.Child = grid;
        stack.Children.Add(border);
        return stack;
    }

    private static bool ShouldRenderWaveformForInput(AudioExportInput input)
        => input.Role is AudioExportInputRole.SystemAudio
            or AudioExportInputRole.MicrophoneAudio
            or AudioExportInputRole.ImportedPrimaryAudio;

    private static string GetWaveformLaneTitle(AudioExportInput input)
        => input.Role switch
        {
            AudioExportInputRole.SystemAudio => "System Audio",
            AudioExportInputRole.MicrophoneAudio => "Microphone",
            AudioExportInputRole.ImportedPrimaryAudio => "Video Audio",
            _ => input.LabelPrefix,
        };

    private async Task AddManualZoomRegionAsync(bool preferSelectionRange)
    {
        if (_sessionData is null)
            return;

        ExportSettings settings = BuildSettings();
        double editedDurationMs = GetEditedDurationMs();
        if (editedDurationMs <= 0)
            return;

        double selectionStartMs = GetSelectionStartMs();
        double selectionEndMs = GetSelectionEndMs();
        bool hasSelection = selectionEndMs - selectionStartMs >= 50;
        double defaultSpanMs = Math.Max(250, settings.ZoomHoldDurationMs + (2 * settings.ZoomTransitionDurationMs));

        double startMs;
        double endMs;
        if (preferSelectionRange && hasSelection)
        {
            startMs = ClampEditedMs(selectionStartMs, editedDurationMs);
            endMs = ClampEditedMs(selectionEndMs, editedDurationMs);
        }
        else
        {
            startMs = ClampEditedMs(PlayheadSlider.Value * 1000.0, editedDurationMs);
            endMs = Math.Min(editedDurationMs, startMs + defaultSpanMs);
            if (endMs - startMs < 250)
            {
                startMs = Math.Max(0, endMs - 250);
            }
        }

        ManualZoomFrameRect rect = ManualZoomAuthoringMath.CreateCenteredRectForZoom(settings.ZoomLevel);
        string regionId = Guid.NewGuid().ToString("N");

        var region = new ManualZoomRegion
        {
            Id = regionId,
            Enabled = true,
            EditedStartMs = startMs,
            EditedEndMs = endMs,
            Left = rect.Left,
            Top = rect.Top,
            Width = rect.Width,
            Height = rect.Height,
            ZoomLevelOverride = settings.ZoomLevel,
        };

        await ApplyManualZoomEditAsync(
            document => ManualZoomEditOperations.AddRegion(document, region),
            "Manual zoom region added.",
            regionId);
    }

    private async Task ApplyManualZoomEditAsync(
        Func<ManualZoomDocument, ManualZoomDocument> edit,
        string successMessage,
        string? preferredSelectionId = null)
    {
        if (_sessionData is null)
            return;

        try
        {
            PausePreviewPlayback();
            ManualZoomDocument updated = edit(_sessionData.ManualZoom);
            updated.Save(_sessionDir);
            _sessionData.ManualZoom = updated;

            _selectedManualZoomRegionId = preferredSelectionId is not null
                ? updated.Regions.FirstOrDefault(region => string.Equals(region.Id, preferredSelectionId, StringComparison.Ordinal))?.Id
                : _selectedManualZoomRegionId;

            if (_selectedManualZoomRegionId is null || updated.Regions.All(region => !string.Equals(region.Id, _selectedManualZoomRegionId, StringComparison.Ordinal)))
                _selectedManualZoomRegionId = updated.Regions.FirstOrDefault()?.Id;

            InvalidatePreviewPlaybackSession();
            RefreshManualZoomUi();
            RequestStillPreview(PlayheadSlider.Value * 1000.0);
            ExportStatusText.Text = successMessage;
        }
        catch (Exception ex)
        {
            ExportStatusText.Text = $"Manual zoom edit failed: {ex.Message}";
        }
    }

    private async Task AddWebcamLayoutEventAsync()
    {
        if (_sessionData is null || !HasWebcamLayoutAuthoring)
            return;

        double editedDurationMs = GetEditedDurationMs();
        if (editedDurationMs <= 0)
            return;

        double startMs = ClampEditedMs(PlayheadSlider.Value * 1000.0, editedDurationMs);
        WebcamLayoutEvent? existingEvent = FindEnabledWebcamLayoutEventContaining(startMs);
        if (existingEvent is not null)
        {
            _selectedWebcamLayoutEventId = existingEvent.Id;
            RefreshWebcamLayoutUi();
            ExportStatusText.Text = "A webcam layout range already covers the current playhead.";
            return;
        }

        double nextStartMs = _sessionData.WebcamLayout.Events
            .Where(webcamEvent => webcamEvent.Enabled && webcamEvent.EditedStartMs > startMs)
            .OrderBy(webcamEvent => webcamEvent.EditedStartMs)
            .Select(webcamEvent => webcamEvent.EditedStartMs)
            .FirstOrDefault(editedDurationMs);

        double defaultDurationMs = Math.Min(1000.0, Math.Max(0, nextStartMs - startMs));
        if (defaultDurationMs < 0.001)
        {
            ExportStatusText.Text = "No space is available at the current playhead for a webcam layout range.";
            return;
        }

        double endMs = Math.Min(nextStartMs, startMs + defaultDurationMs);

        string eventId = Guid.NewGuid().ToString("N");
        var webcamEvent = new WebcamLayoutEvent
        {
            Id = eventId,
            Enabled = true,
            EditedStartMs = startMs,
            EditedEndMs = endMs,
            Mode = WebcamLayoutMode.FullScreen,
        };

        await ApplyWebcamLayoutEditAsync(
            document => WebcamLayoutEditOperations.AddEvent(document, webcamEvent),
            "Webcam layout range added.",
            eventId);
    }

    private async Task ApplyWebcamLayoutEditAsync(
        Func<WebcamLayoutDocument, WebcamLayoutDocument> edit,
        string successMessage,
        string? preferredSelectionId = null)
    {
        if (_sessionData is null)
            return;

        try
        {
            PausePreviewPlayback();
            WebcamLayoutDocument updated = edit(_sessionData.WebcamLayout);
            updated.Save(_sessionDir);
            _sessionData.WebcamLayout = updated;

            _selectedWebcamLayoutEventId = preferredSelectionId is not null
                ? updated.Events.FirstOrDefault(webcamEvent => string.Equals(webcamEvent.Id, preferredSelectionId, StringComparison.Ordinal))?.Id
                : _selectedWebcamLayoutEventId;

            if (_selectedWebcamLayoutEventId is null
                || updated.Events.All(webcamEvent => !string.Equals(webcamEvent.Id, _selectedWebcamLayoutEventId, StringComparison.Ordinal)))
            {
                _selectedWebcamLayoutEventId = updated.Events.FirstOrDefault()?.Id;
            }

            InvalidatePreviewPlaybackSession();
            RefreshWebcamLayoutUi();
            RequestStillPreview(PlayheadSlider.Value * 1000.0);
            ExportStatusText.Text = successMessage;
        }
        catch (Exception ex)
        {
            ExportStatusText.Text = $"Webcam layout edit failed: {ex.Message}";
        }
    }

    private async Task AddCursorVisibilityRangeAsync()
    {
        if (_sessionData is null)
            return;

        double editedDurationMs = GetEditedDurationMs();
        if (editedDurationMs <= 0)
            return;

        double selectionStartMs = GetSelectionStartMs();
        double selectionEndMs = GetSelectionEndMs();
        bool hasSelection = selectionEndMs - selectionStartMs >= 50;
        double startMs = hasSelection
            ? ClampEditedMs(selectionStartMs, editedDurationMs)
            : ClampEditedMs(PlayheadSlider.Value * 1000.0, editedDurationMs);

        CursorVisibilityRange? existingRange = _sessionData.CursorVisibility.Ranges
            .FirstOrDefault(range => range.Enabled
                && range.EditedStartMs <= startMs
                && startMs < range.EditedEndMs);
        if (existingRange is not null)
        {
            _selectedCursorVisibilityRangeId = existingRange.Id;
            RefreshCursorVisibilityUi();
            ExportStatusText.Text = "A cursor visibility range already covers the current playhead.";
            return;
        }

        double nextStartMs = _sessionData.CursorVisibility.Ranges
            .Where(range => range.Enabled && range.EditedStartMs > startMs)
            .OrderBy(range => range.EditedStartMs)
            .Select(range => range.EditedStartMs)
            .FirstOrDefault(editedDurationMs);

        double endMs;
        if (hasSelection)
        {
            endMs = Math.Min(nextStartMs, ClampEditedMs(selectionEndMs, editedDurationMs));
        }
        else
        {
            double defaultDurationMs = Math.Min(1000.0, Math.Max(0, nextStartMs - startMs));
            if (defaultDurationMs < 0.001)
            {
                ExportStatusText.Text = "No space is available at the current playhead for a cursor visibility range.";
                return;
            }

            endMs = Math.Min(nextStartMs, startMs + defaultDurationMs);
        }

        if (endMs - startMs < 0.001)
        {
            ExportStatusText.Text = "No space is available at the current selection for a cursor visibility range.";
            return;
        }

        string rangeId = Guid.NewGuid().ToString("N");
        var range = new CursorVisibilityRange
        {
            Id = rangeId,
            Enabled = true,
            EditedStartMs = startMs,
            EditedEndMs = endMs,
        };

        await ApplyCursorVisibilityEditAsync(
            document => CursorVisibilityEditOperations.AddRange(document, range),
            "Cursor visibility range added.",
            rangeId);
    }

    private async Task ApplyCursorVisibilityEditAsync(
        Func<CursorVisibilityDocument, CursorVisibilityDocument> edit,
        string successMessage,
        string? preferredSelectionId = null)
    {
        if (_sessionData is null)
            return;

        try
        {
            PausePreviewPlayback();
            CursorVisibilityDocument updated = edit(_sessionData.CursorVisibility);
            updated.Save(_sessionDir);
            _sessionData.CursorVisibility = updated;

            _selectedCursorVisibilityRangeId = preferredSelectionId is not null
                ? updated.Ranges.FirstOrDefault(range => string.Equals(range.Id, preferredSelectionId, StringComparison.Ordinal))?.Id
                : _selectedCursorVisibilityRangeId;

            if (_selectedCursorVisibilityRangeId is null
                || updated.Ranges.All(range => !string.Equals(range.Id, _selectedCursorVisibilityRangeId, StringComparison.Ordinal)))
            {
                _selectedCursorVisibilityRangeId = updated.Ranges.FirstOrDefault()?.Id;
            }

            InvalidatePreviewPlaybackSession();
            RefreshCursorVisibilityUi();
            RequestStillPreview(PlayheadSlider.Value * 1000.0);
            ExportStatusText.Text = successMessage;
        }
        catch (Exception ex)
        {
            ExportStatusText.Text = $"Cursor visibility edit failed: {ex.Message}";
        }
    }

    private async Task AddSegmentVolumeRangeAsync()
    {
        if (_sessionData is null || !HasSegmentVolumeAuthoring)
            return;

        double editedDurationMs = GetEditedDurationMs();
        if (editedDurationMs <= 0)
            return;

        double selectionStartMs = GetSelectionStartMs();
        double selectionEndMs = GetSelectionEndMs();
        bool hasSelection = selectionEndMs - selectionStartMs >= 50;
        double startMs = hasSelection
            ? ClampEditedMs(selectionStartMs, editedDurationMs)
            : ClampEditedMs(PlayheadSlider.Value * 1000.0, editedDurationMs);

        SegmentVolumeRange? existingRange = _sessionData.SegmentVolume.Ranges
            .FirstOrDefault(range => range.Enabled
                && range.EditedStartMs <= startMs
                && startMs < range.EditedEndMs);
        if (existingRange is not null)
        {
            _selectedSegmentVolumeRangeId = existingRange.Id;
            RefreshSegmentVolumeUi();
            ExportStatusText.Text = "A segment volume range already covers the current playhead.";
            return;
        }

        double nextStartMs = _sessionData.SegmentVolume.Ranges
            .Where(range => range.Enabled && range.EditedStartMs > startMs)
            .OrderBy(range => range.EditedStartMs)
            .Select(range => range.EditedStartMs)
            .FirstOrDefault(editedDurationMs);

        double endMs;
        if (hasSelection)
        {
            endMs = Math.Min(nextStartMs, ClampEditedMs(selectionEndMs, editedDurationMs));
        }
        else
        {
            double defaultDurationMs = Math.Min(1000.0, Math.Max(0, nextStartMs - startMs));
            if (defaultDurationMs < 0.001)
            {
                ExportStatusText.Text = "No space is available at the current playhead for a segment volume range.";
                return;
            }

            endMs = Math.Min(nextStartMs, startMs + defaultDurationMs);
        }

        if (endMs - startMs < 0.001)
        {
            ExportStatusText.Text = "No space is available at the current selection for a segment volume range.";
            return;
        }

        string rangeId = Guid.NewGuid().ToString("N");
        var range = new SegmentVolumeRange
        {
            Id = rangeId,
            Enabled = true,
            EditedStartMs = startMs,
            EditedEndMs = endMs,
            Gain = 1.0,
        };

        await ApplySegmentVolumeEditAsync(
            document => SegmentVolumeEditOperations.AddRange(document, range),
            "Segment volume range added.",
            rangeId);
    }

    private async Task ApplySegmentVolumeEditAsync(
        Func<SegmentVolumeDocument, SegmentVolumeDocument> edit,
        string successMessage,
        string? preferredSelectionId = null)
    {
        if (_sessionData is null)
            return;

        try
        {
            PausePreviewPlayback();
            SegmentVolumeDocument updated = edit(_sessionData.SegmentVolume);
            updated.Save(_sessionDir);
            _sessionData.SegmentVolume = updated;

            _selectedSegmentVolumeRangeId = preferredSelectionId is not null
                ? updated.Ranges.FirstOrDefault(range => string.Equals(range.Id, preferredSelectionId, StringComparison.Ordinal))?.Id
                : _selectedSegmentVolumeRangeId;

            if (_selectedSegmentVolumeRangeId is null
                || updated.Ranges.All(range => !string.Equals(range.Id, _selectedSegmentVolumeRangeId, StringComparison.Ordinal)))
            {
                _selectedSegmentVolumeRangeId = updated.Ranges.FirstOrDefault()?.Id;
            }

            InvalidatePreviewPlaybackSession();
            RefreshSegmentVolumeUi();
            RequestStillPreview(PlayheadSlider.Value * 1000.0);
            ExportStatusText.Text = successMessage;
        }
        catch (Exception ex)
        {
            ExportStatusText.Text = $"Segment volume edit failed: {ex.Message}";
        }
    }

    private void RefreshManualZoomUi()
    {
        if (!_ready)
            return;

        ManualZoomDocument? document = _sessionData?.ManualZoom;
        int regionCount = document?.Regions.Count ?? 0;
        bool hasSelection = document is not null
            && _selectedManualZoomRegionId is not null
            && document.Regions.Any(region => string.Equals(region.Id, _selectedManualZoomRegionId, StringComparison.Ordinal));

        if (!hasSelection)
            _selectedManualZoomRegionId = document?.Regions.FirstOrDefault()?.Id;

        ManualZoomRegion? selectedRegion = GetSelectedManualZoomRegion();

        _isManualZoomUiUpdating = true;
        try
        {
            double durationSeconds = GetEditedDurationSeconds();
            ManualZoomStartBox.Maximum = durationSeconds;
            ManualZoomEndBox.Maximum = durationSeconds;

            bool isRegionSelected = selectedRegion is not null;
            ManualZoomStartBox.IsEnabled = isRegionSelected;
            ManualZoomEndBox.IsEnabled = isRegionSelected;
            ManualZoomLeftBox.IsEnabled = isRegionSelected;
            ManualZoomTopBox.IsEnabled = isRegionSelected;
            ManualZoomWidthBox.IsEnabled = isRegionSelected;
            ManualZoomHeightBox.IsEnabled = isRegionSelected;
            DeleteManualZoomRegionButton.IsEnabled = isRegionSelected;
            ClearManualZoomRegionsButton.IsEnabled = regionCount > 0;

            if (selectedRegion is null)
            {
                ManualZoomSelectionText.Text = regionCount == 0
                    ? "No manual zoom region selected."
                    : "Select a region from the timeline lane.";
                ManualZoomTimingSummaryText.Text = "Transition and hold timing will appear once a region is selected.";
                ManualZoomStartBox.Value = 0;
                ManualZoomEndBox.Value = 0;
                ManualZoomLeftBox.Value = 0;
                ManualZoomTopBox.Value = 0;
                ManualZoomWidthBox.Value = 50;
                ManualZoomHeightBox.Value = 50;
            }
            else
            {
                ManualZoomSelectionText.Text = $"Selected region: {selectedRegion.Id}";
                ManualZoomStartBox.Value = selectedRegion.EditedStartMs / 1000.0;
                ManualZoomEndBox.Value = selectedRegion.EditedEndMs / 1000.0;
                ManualZoomLeftBox.Value = selectedRegion.Left * 100.0;
                ManualZoomTopBox.Value = selectedRegion.Top * 100.0;
                ManualZoomWidthBox.Value = selectedRegion.Width * 100.0;
                ManualZoomHeightBox.Value = selectedRegion.Height * 100.0;

                double spanMs = selectedRegion.EditedEndMs - selectedRegion.EditedStartMs;
                int transitionMs = BuildSettings().ZoomTransitionDurationMs;
                double effectiveHoldMs = Math.Max(0, spanMs - (2 * transitionMs));
                ManualZoomTimingSummaryText.Text =
                    $"Span {spanMs / 1000.0:F2}s · Transition {transitionMs} ms · Effective hold {effectiveHoldMs / 1000.0:F2}s";
            }

            ManualZoomLaneSummaryText.Text = regionCount == 0
                ? "No manual zoom regions"
                : $"{regionCount} manual zoom region(s)";
            ManualZoomTimelineEmptyText.Visibility = regionCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _isManualZoomUiUpdating = false;
        }

        RenderManualZoomTimeline();
        UpdateManualZoomOverlay();
    }

    private void RefreshWebcamLayoutUi()
    {
        if (!_ready)
            return;

        bool hasAuthoring = HasWebcamLayoutAuthoring;
        WebcamLayoutTimelineSection.Visibility = hasAuthoring ? Visibility.Visible : Visibility.Collapsed;
        WebcamLayoutDetailSection.Visibility = hasAuthoring ? Visibility.Visible : Visibility.Collapsed;

        if (!hasAuthoring)
            return;

        WebcamLayoutDocument? document = _sessionData?.WebcamLayout;
        int eventCount = document?.Events.Count ?? 0;
        bool hasSelection = document is not null
            && _selectedWebcamLayoutEventId is not null
            && document.Events.Any(webcamEvent => string.Equals(webcamEvent.Id, _selectedWebcamLayoutEventId, StringComparison.Ordinal));

        if (!hasSelection)
            _selectedWebcamLayoutEventId = document?.Events.FirstOrDefault()?.Id;

        WebcamLayoutEvent? selectedEvent = GetSelectedWebcamLayoutEvent();

        _isWebcamLayoutUiUpdating = true;
        try
        {
            double durationSeconds = GetEditedDurationSeconds();
            WebcamLayoutStartBox.Maximum = durationSeconds;
            WebcamLayoutEndBox.Maximum = durationSeconds;

            bool isEventSelected = selectedEvent is not null;
            AddWebcamLayoutEventButton.IsEnabled = document is not null;
            WebcamLayoutStartBox.IsEnabled = isEventSelected;
            WebcamLayoutEndBox.IsEnabled = isEventSelected;
            WebcamLayoutModeCombo.IsEnabled = isEventSelected;
            DeleteWebcamLayoutEventButton.IsEnabled = isEventSelected;
            ClearWebcamLayoutEventsButton.IsEnabled = eventCount > 0;

            if (selectedEvent is null)
            {
                WebcamLayoutSelectionText.Text = eventCount == 0
                    ? "No webcam layout range selected."
                    : "Select a range from the timeline lane.";
                WebcamLayoutStartBox.Value = 0;
                WebcamLayoutEndBox.Value = 0;
                WebcamLayoutModeCombo.SelectedIndex = 0;
            }
            else
            {
                WebcamLayoutSelectionText.Text =
                    $"Selected range: {selectedEvent.EditedStartMs / 1000.0:F2}s - {selectedEvent.EditedEndMs / 1000.0:F2}s • {FormatWebcamLayoutModeLabel(selectedEvent.Mode)}";
                WebcamLayoutStartBox.Value = selectedEvent.EditedStartMs / 1000.0;
                WebcamLayoutEndBox.Value = selectedEvent.EditedEndMs / 1000.0;
                WebcamLayoutModeCombo.SelectedIndex = (int)selectedEvent.Mode;
            }

            WebcamLayoutTimingSummaryText.Text = selectedEvent is null
                ? "The selected mode applies from the start to the end timestamp, then returns to Picture-in-Picture."
                : $"{FormatWebcamLayoutModeLabel(selectedEvent.Mode)} applies from {selectedEvent.EditedStartMs / 1000.0:F2}s to {selectedEvent.EditedEndMs / 1000.0:F2}s, then returns to Picture-in-Picture.";

            WebcamLayoutLaneSummaryText.Text = eventCount == 0
                ? "No webcam layout ranges"
                : $"{eventCount} webcam layout range(s)";
            WebcamLayoutTimelineEmptyText.Visibility = eventCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _isWebcamLayoutUiUpdating = false;
        }

        RenderWebcamLayoutTimeline();
    }

    private void RefreshCursorVisibilityUi()
    {
        if (!_ready)
            return;

        CursorVisibilityDocument? document = _sessionData?.CursorVisibility;
        int rangeCount = document?.Ranges.Count ?? 0;
        bool hasSelection = document is not null
            && _selectedCursorVisibilityRangeId is not null
            && document.Ranges.Any(range => string.Equals(range.Id, _selectedCursorVisibilityRangeId, StringComparison.Ordinal));

        if (!hasSelection)
            _selectedCursorVisibilityRangeId = document?.Ranges.FirstOrDefault()?.Id;

        CursorVisibilityRange? selectedRange = GetSelectedCursorVisibilityRange();

        _isCursorVisibilityUiUpdating = true;
        try
        {
            double durationSeconds = GetEditedDurationSeconds();
            CursorVisibilityStartBox.Maximum = durationSeconds;
            CursorVisibilityEndBox.Maximum = durationSeconds;

            bool isRangeSelected = selectedRange is not null;
            AddCursorVisibilityRangeButton.IsEnabled = document is not null;
            CursorVisibilityStartBox.IsEnabled = isRangeSelected;
            CursorVisibilityEndBox.IsEnabled = isRangeSelected;
            DeleteCursorVisibilityRangeButton.IsEnabled = isRangeSelected;
            ClearCursorVisibilityRangesButton.IsEnabled = rangeCount > 0;

            if (selectedRange is null)
            {
                CursorVisibilitySelectionText.Text = rangeCount == 0
                    ? "No cursor-hidden range selected."
                    : "Select a range from the timeline lane.";
                CursorVisibilityTimingSummaryText.Text = "The cursor remains visible outside authored hidden ranges, subject to existing idle-hide behavior.";
                CursorVisibilityStartBox.Value = 0;
                CursorVisibilityEndBox.Value = 0;
            }
            else
            {
                CursorVisibilitySelectionText.Text =
                    $"Selected hidden range: {selectedRange.EditedStartMs / 1000.0:F2}s - {selectedRange.EditedEndMs / 1000.0:F2}s";
                CursorVisibilityStartBox.Value = selectedRange.EditedStartMs / 1000.0;
                CursorVisibilityEndBox.Value = selectedRange.EditedEndMs / 1000.0;
                CursorVisibilityTimingSummaryText.Text =
                    $"The cursor is forced hidden from {selectedRange.EditedStartMs / 1000.0:F2}s to {selectedRange.EditedEndMs / 1000.0:F2}s. Click indicators still render during this range.";
            }

            CursorVisibilityLaneSummaryText.Text = rangeCount == 0
                ? "No cursor-hidden ranges"
                : $"{rangeCount} cursor-hidden range(s)";
            CursorVisibilityTimelineEmptyText.Visibility = rangeCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _isCursorVisibilityUiUpdating = false;
        }

        RenderCursorVisibilityTimeline();
    }

    private void RefreshSegmentVolumeUi()
    {
        if (!_ready)
            return;

        bool hasAuthoring = HasSegmentVolumeAuthoring;
        SegmentVolumeTimelineSection.Visibility = hasAuthoring ? Visibility.Visible : Visibility.Collapsed;
        SegmentVolumeDetailSection.Visibility = hasAuthoring ? Visibility.Visible : Visibility.Collapsed;

        if (!hasAuthoring)
            return;

        SegmentVolumeDocument? document = _sessionData?.SegmentVolume;
        int rangeCount = document?.Ranges.Count ?? 0;
        bool hasSelection = document is not null
            && _selectedSegmentVolumeRangeId is not null
            && document.Ranges.Any(range => string.Equals(range.Id, _selectedSegmentVolumeRangeId, StringComparison.Ordinal));

        if (!hasSelection)
            _selectedSegmentVolumeRangeId = document?.Ranges.FirstOrDefault()?.Id;

        SegmentVolumeRange? selectedRange = GetSelectedSegmentVolumeRange();

        _isSegmentVolumeUiUpdating = true;
        try
        {
            double durationSeconds = GetEditedDurationSeconds();
            SegmentVolumeStartBox.Maximum = durationSeconds;
            SegmentVolumeEndBox.Maximum = durationSeconds;

            bool isRangeSelected = selectedRange is not null;
            AddSegmentVolumeRangeButton.IsEnabled = document is not null;
            SegmentVolumeStartBox.IsEnabled = isRangeSelected;
            SegmentVolumeEndBox.IsEnabled = isRangeSelected;
            SegmentVolumeGainBox.IsEnabled = isRangeSelected;
            DeleteSegmentVolumeRangeButton.IsEnabled = isRangeSelected;
            ClearSegmentVolumeRangesButton.IsEnabled = rangeCount > 0;

            if (selectedRange is null)
            {
                SegmentVolumeSelectionText.Text = rangeCount == 0
                    ? "No segment volume range selected."
                    : "Select a range from the timeline lane.";
                SegmentVolumeTimingSummaryText.Text = "Recorded audio stays at 100% outside authored segment volume ranges.";
                SegmentVolumeStartBox.Value = 0;
                SegmentVolumeEndBox.Value = 0;
                SegmentVolumeGainBox.Value = 100;
            }
            else
            {
                SegmentVolumeSelectionText.Text =
                    $"Selected volume range: {selectedRange.EditedStartMs / 1000.0:F2}s - {selectedRange.EditedEndMs / 1000.0:F2}s • {FormatSegmentVolumePercent(selectedRange.Gain)}";
                SegmentVolumeStartBox.Value = selectedRange.EditedStartMs / 1000.0;
                SegmentVolumeEndBox.Value = selectedRange.EditedEndMs / 1000.0;
                SegmentVolumeGainBox.Value = selectedRange.Gain * 100.0;
                SegmentVolumeTimingSummaryText.Text =
                    $"Recorded system and microphone audio play at {FormatSegmentVolumePercent(selectedRange.Gain)} from {selectedRange.EditedStartMs / 1000.0:F2}s to {selectedRange.EditedEndMs / 1000.0:F2}s. Outside this range, recorded audio remains at 100%.";
            }

            SegmentVolumeLaneSummaryText.Text = rangeCount == 0
                ? "No segment volume ranges"
                : $"{rangeCount} segment volume range(s)";
            SegmentVolumeTimelineEmptyText.Visibility = rangeCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _isSegmentVolumeUiUpdating = false;
        }

        RenderSegmentVolumeTimeline();
        RefreshAudioWaveformUi();
    }

    private void RenderManualZoomTimeline()
    {
        ManualZoomTimelineCanvas.Children.Clear();

        ManualZoomDocument? document = _sessionData?.ManualZoom;
        if (document is null || document.Regions.Count == 0)
            return;

        double canvasWidth = ManualZoomTimelineCanvas.ActualWidth;
        double canvasHeight = ManualZoomTimelineCanvas.Height;
        double durationMs = GetEditedDurationMs();
        if (canvasWidth <= 1 || durationMs <= 0)
            return;

        foreach (ManualZoomRegion region in document.Regions.OrderBy(region => region.EditedStartMs))
        {
            double previewStartMs = string.Equals(region.Id, _manualZoomTimelineDragRegionId, StringComparison.Ordinal)
                && _manualZoomTimelinePreviewStartMs.HasValue
                ? _manualZoomTimelinePreviewStartMs.Value
                : region.EditedStartMs;
            double previewEndMs = string.Equals(region.Id, _manualZoomTimelineDragRegionId, StringComparison.Ordinal)
                && _manualZoomTimelinePreviewEndMs.HasValue
                ? _manualZoomTimelinePreviewEndMs.Value
                : region.EditedEndMs;

            double left = (previewStartMs / durationMs) * canvasWidth;
            double width = Math.Max(28, ((previewEndMs - previewStartMs) / durationMs) * canvasWidth);
            width = Math.Min(width, canvasWidth - left);

            var container = new Grid
            {
                Width = width,
                Height = Math.Max(28, canvasHeight - 8),
                Tag = region.Id,
            };

            var body = new Border
            {
                Tag = new ManualZoomTimelineInteraction(region.Id, ManualZoomTimelineDragMode.Move),
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(
                    string.Equals(region.Id, _selectedManualZoomRegionId, StringComparison.Ordinal)
                        ? Colors.Orange
                        : Colors.SlateBlue),
                BorderBrush = new SolidColorBrush(Colors.White),
                BorderThickness = string.Equals(region.Id, _selectedManualZoomRegionId, StringComparison.Ordinal)
                    ? new Thickness(2)
                    : new Thickness(1),
                Child = new TextBlock
                {
                    Text = $"{previewStartMs / 1000.0:F1}s - {previewEndMs / 1000.0:F1}s",
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = new SolidColorBrush(Colors.White),
                    FontSize = 10,
                    Margin = new Thickness(10, 0, 10, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            };
            body.PointerPressed += OnManualZoomTimelineInteractionPressed;

            var leftHandle = new Border
            {
                Tag = new ManualZoomTimelineInteraction(region.Id, ManualZoomTimelineDragMode.ResizeStart),
                Width = 8,
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(160, 255, 255, 255)),
                CornerRadius = new CornerRadius(6, 0, 0, 6),
            };
            leftHandle.PointerPressed += OnManualZoomTimelineInteractionPressed;

            var rightHandle = new Border
            {
                Tag = new ManualZoomTimelineInteraction(region.Id, ManualZoomTimelineDragMode.ResizeEnd),
                Width = 8,
                HorizontalAlignment = HorizontalAlignment.Right,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(160, 255, 255, 255)),
                CornerRadius = new CornerRadius(0, 6, 6, 0),
            };
            rightHandle.PointerPressed += OnManualZoomTimelineInteractionPressed;

            container.Children.Add(body);
            container.Children.Add(leftHandle);
            container.Children.Add(rightHandle);

            Canvas.SetLeft(container, left);
            Canvas.SetTop(container, 4);
            ManualZoomTimelineCanvas.Children.Add(container);
        }
    }

    private void RenderWebcamLayoutTimeline()
    {
        WebcamLayoutTimelineCanvas.Children.Clear();

        WebcamLayoutDocument? document = _sessionData?.WebcamLayout;
        if (document is null || document.Events.Count == 0)
            return;

        double canvasWidth = WebcamLayoutTimelineCanvas.ActualWidth;
        double canvasHeight = WebcamLayoutTimelineCanvas.Height;
        double durationMs = GetEditedDurationMs();
        if (canvasWidth <= 1 || durationMs <= 0)
            return;

        foreach (WebcamLayoutEvent webcamEvent in document.Events.OrderBy(webcamEvent => webcamEvent.EditedStartMs))
        {
            double previewStartMs = string.Equals(webcamEvent.Id, _webcamLayoutTimelineDragEventId, StringComparison.Ordinal)
                && _webcamLayoutTimelinePreviewStartMs.HasValue
                ? _webcamLayoutTimelinePreviewStartMs.Value
                : webcamEvent.EditedStartMs;
            double previewEndMs = string.Equals(webcamEvent.Id, _webcamLayoutTimelineDragEventId, StringComparison.Ordinal)
                && _webcamLayoutTimelinePreviewEndMs.HasValue
                ? _webcamLayoutTimelinePreviewEndMs.Value
                : webcamEvent.EditedEndMs;
            bool isSelected = string.Equals(webcamEvent.Id, _selectedWebcamLayoutEventId, StringComparison.Ordinal);
            double left = (previewStartMs / durationMs) * canvasWidth;
            double width = Math.Max(36, ((previewEndMs - previewStartMs) / durationMs) * canvasWidth);
            width = Math.Min(width, canvasWidth - left);

            var container = new Grid
            {
                Width = width,
                Height = Math.Max(36, canvasHeight - 8),
                Tag = webcamEvent.Id,
            };

            var body = new Border
            {
                Tag = new WebcamLayoutTimelineInteraction(webcamEvent.Id, WebcamLayoutTimelineDragMode.Move),
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(isSelected ? Colors.MediumSeaGreen : Colors.SteelBlue),
                BorderBrush = new SolidColorBrush(Colors.White),
                BorderThickness = isSelected ? new Thickness(2) : new Thickness(1),
                Padding = new Thickness(10, 4, 10, 4),
                Child = new TextBlock
                {
                    Text = $"{previewStartMs / 1000.0:F1}s - {previewEndMs / 1000.0:F1}s • {FormatWebcamLayoutModeLabel(webcamEvent.Mode)}",
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = new SolidColorBrush(Colors.White),
                    FontSize = 10,
                    Margin = new Thickness(8, 0, 8, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            };
            body.PointerPressed += OnWebcamLayoutTimelineInteractionPressed;

            var leftHandle = new Border
            {
                Tag = new WebcamLayoutTimelineInteraction(webcamEvent.Id, WebcamLayoutTimelineDragMode.ResizeStart),
                Width = 8,
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(160, 255, 255, 255)),
                CornerRadius = new CornerRadius(6, 0, 0, 6),
            };
            leftHandle.PointerPressed += OnWebcamLayoutTimelineInteractionPressed;

            var rightHandle = new Border
            {
                Tag = new WebcamLayoutTimelineInteraction(webcamEvent.Id, WebcamLayoutTimelineDragMode.ResizeEnd),
                Width = 8,
                HorizontalAlignment = HorizontalAlignment.Right,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(160, 255, 255, 255)),
                CornerRadius = new CornerRadius(0, 6, 6, 0),
            };
            rightHandle.PointerPressed += OnWebcamLayoutTimelineInteractionPressed;

            container.Children.Add(body);
            container.Children.Add(leftHandle);
            container.Children.Add(rightHandle);

            Canvas.SetLeft(container, left);
            Canvas.SetTop(container, 4);
            WebcamLayoutTimelineCanvas.Children.Add(container);
        }
    }

    private void RenderCursorVisibilityTimeline()
    {
        CursorVisibilityTimelineCanvas.Children.Clear();

        CursorVisibilityDocument? document = _sessionData?.CursorVisibility;
        if (document is null || document.Ranges.Count == 0)
            return;

        double canvasWidth = CursorVisibilityTimelineCanvas.ActualWidth;
        double canvasHeight = CursorVisibilityTimelineCanvas.Height;
        double durationMs = GetEditedDurationMs();
        if (canvasWidth <= 1 || durationMs <= 0)
            return;

        foreach (CursorVisibilityRange range in document.Ranges.OrderBy(range => range.EditedStartMs))
        {
            double previewStartMs = string.Equals(range.Id, _cursorVisibilityTimelineDragRangeId, StringComparison.Ordinal)
                && _cursorVisibilityTimelinePreviewStartMs.HasValue
                ? _cursorVisibilityTimelinePreviewStartMs.Value
                : range.EditedStartMs;
            double previewEndMs = string.Equals(range.Id, _cursorVisibilityTimelineDragRangeId, StringComparison.Ordinal)
                && _cursorVisibilityTimelinePreviewEndMs.HasValue
                ? _cursorVisibilityTimelinePreviewEndMs.Value
                : range.EditedEndMs;
            bool isSelected = string.Equals(range.Id, _selectedCursorVisibilityRangeId, StringComparison.Ordinal);
            double left = (previewStartMs / durationMs) * canvasWidth;
            double width = Math.Max(32, ((previewEndMs - previewStartMs) / durationMs) * canvasWidth);
            width = Math.Min(width, canvasWidth - left);

            var container = new Grid
            {
                Width = width,
                Height = Math.Max(32, canvasHeight - 8),
                Tag = range.Id,
            };

            var body = new Border
            {
                Tag = new CursorVisibilityTimelineInteraction(range.Id, CursorVisibilityTimelineDragMode.Move),
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(isSelected ? Colors.IndianRed : Colors.Firebrick),
                BorderBrush = new SolidColorBrush(Colors.White),
                BorderThickness = isSelected ? new Thickness(2) : new Thickness(1),
                Padding = new Thickness(10, 4, 10, 4),
                Child = new TextBlock
                {
                    Text = $"{previewStartMs / 1000.0:F1}s - {previewEndMs / 1000.0:F1}s • Hidden",
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = new SolidColorBrush(Colors.White),
                    FontSize = 10,
                    Margin = new Thickness(8, 0, 8, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            };
            body.PointerPressed += OnCursorVisibilityTimelineInteractionPressed;

            var leftHandle = new Border
            {
                Tag = new CursorVisibilityTimelineInteraction(range.Id, CursorVisibilityTimelineDragMode.ResizeStart),
                Width = 8,
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(160, 255, 255, 255)),
                CornerRadius = new CornerRadius(6, 0, 0, 6),
            };
            leftHandle.PointerPressed += OnCursorVisibilityTimelineInteractionPressed;

            var rightHandle = new Border
            {
                Tag = new CursorVisibilityTimelineInteraction(range.Id, CursorVisibilityTimelineDragMode.ResizeEnd),
                Width = 8,
                HorizontalAlignment = HorizontalAlignment.Right,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(160, 255, 255, 255)),
                CornerRadius = new CornerRadius(0, 6, 6, 0),
            };
            rightHandle.PointerPressed += OnCursorVisibilityTimelineInteractionPressed;

            container.Children.Add(body);
            container.Children.Add(leftHandle);
            container.Children.Add(rightHandle);

            Canvas.SetLeft(container, left);
            Canvas.SetTop(container, 4);
            CursorVisibilityTimelineCanvas.Children.Add(container);
        }
    }

    private void RenderSegmentVolumeTimeline()
    {
        SegmentVolumeTimelineCanvas.Children.Clear();

        SegmentVolumeDocument? document = _sessionData?.SegmentVolume;
        if (document is null || document.Ranges.Count == 0)
            return;

        double canvasWidth = SegmentVolumeTimelineCanvas.ActualWidth;
        double canvasHeight = SegmentVolumeTimelineCanvas.Height;
        double durationMs = GetEditedDurationMs();
        if (canvasWidth <= 1 || durationMs <= 0)
            return;

        foreach (SegmentVolumeRange range in document.Ranges.OrderBy(range => range.EditedStartMs))
        {
            double previewStartMs = string.Equals(range.Id, _segmentVolumeTimelineDragRangeId, StringComparison.Ordinal)
                && _segmentVolumeTimelinePreviewStartMs.HasValue
                ? _segmentVolumeTimelinePreviewStartMs.Value
                : range.EditedStartMs;
            double previewEndMs = string.Equals(range.Id, _segmentVolumeTimelineDragRangeId, StringComparison.Ordinal)
                && _segmentVolumeTimelinePreviewEndMs.HasValue
                ? _segmentVolumeTimelinePreviewEndMs.Value
                : range.EditedEndMs;
            bool isSelected = string.Equals(range.Id, _selectedSegmentVolumeRangeId, StringComparison.Ordinal);
            double left = (previewStartMs / durationMs) * canvasWidth;
            double width = Math.Max(32, ((previewEndMs - previewStartMs) / durationMs) * canvasWidth);
            width = Math.Min(width, canvasWidth - left);

            var container = new Grid
            {
                Width = width,
                Height = Math.Max(32, canvasHeight - 8),
                Tag = range.Id,
            };

            var body = new Border
            {
                Tag = new SegmentVolumeTimelineInteraction(range.Id, SegmentVolumeTimelineDragMode.Move),
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(isSelected ? Colors.SeaGreen : Colors.ForestGreen),
                BorderBrush = new SolidColorBrush(Colors.White),
                BorderThickness = isSelected ? new Thickness(2) : new Thickness(1),
                Padding = new Thickness(10, 4, 10, 4),
                Child = new TextBlock
                {
                    Text = $"{previewStartMs / 1000.0:F1}s - {previewEndMs / 1000.0:F1}s • {FormatSegmentVolumePercent(range.Gain)}",
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = new SolidColorBrush(Colors.White),
                    FontSize = 10,
                    Margin = new Thickness(8, 0, 8, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            };
            body.PointerPressed += OnSegmentVolumeTimelineInteractionPressed;

            var leftHandle = new Border
            {
                Tag = new SegmentVolumeTimelineInteraction(range.Id, SegmentVolumeTimelineDragMode.ResizeStart),
                Width = 8,
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(160, 255, 255, 255)),
                CornerRadius = new CornerRadius(6, 0, 0, 6),
            };
            leftHandle.PointerPressed += OnSegmentVolumeTimelineInteractionPressed;

            var rightHandle = new Border
            {
                Tag = new SegmentVolumeTimelineInteraction(range.Id, SegmentVolumeTimelineDragMode.ResizeEnd),
                Width = 8,
                HorizontalAlignment = HorizontalAlignment.Right,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(160, 255, 255, 255)),
                CornerRadius = new CornerRadius(0, 6, 6, 0),
            };
            rightHandle.PointerPressed += OnSegmentVolumeTimelineInteractionPressed;

            container.Children.Add(body);
            container.Children.Add(leftHandle);
            container.Children.Add(rightHandle);

            Canvas.SetLeft(container, left);
            Canvas.SetTop(container, 4);
            SegmentVolumeTimelineCanvas.Children.Add(container);
        }
    }

    private void OnManualZoomTimelineInteractionPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_sessionData is null || sender is not FrameworkElement element || element.Tag is not ManualZoomTimelineInteraction interaction)
            return;

        ManualZoomRegion? region = _sessionData.ManualZoom.Regions
            .FirstOrDefault(candidate => string.Equals(candidate.Id, interaction.RegionId, StringComparison.Ordinal));
        if (region is null)
            return;

        _selectedManualZoomRegionId = interaction.RegionId;
        _manualZoomTimelineDragRegionId = interaction.RegionId;
        _manualZoomTimelineDragMode = interaction.Mode;
        _manualZoomTimelineDragStartPoint = e.GetCurrentPoint(ManualZoomTimelineCanvas).Position;
        _manualZoomTimelineDragOriginalStartMs = region.EditedStartMs;
        _manualZoomTimelineDragOriginalEndMs = region.EditedEndMs;
        _manualZoomTimelinePreviewStartMs = region.EditedStartMs;
        _manualZoomTimelinePreviewEndMs = region.EditedEndMs;
        _isManualZoomTimelineDragging = true;
        ManualZoomTimelineCanvas.CapturePointer(e.Pointer);
        RefreshManualZoomUi();
        e.Handled = true;
    }

    private void OnWebcamLayoutTimelineInteractionPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_sessionData is null || sender is not FrameworkElement element)
            return;

        WebcamLayoutTimelineInteraction interaction = element.Tag is WebcamLayoutTimelineInteraction directInteraction
            ? directInteraction
            : element.Parent is FrameworkElement parent && parent.Tag is WebcamLayoutTimelineInteraction parentInteraction
                ? parentInteraction
                : default;
        if (string.IsNullOrWhiteSpace(interaction.EventId))
            return;

        WebcamLayoutEvent? webcamEvent = _sessionData.WebcamLayout.Events
            .FirstOrDefault(candidate => string.Equals(candidate.Id, interaction.EventId, StringComparison.Ordinal));
        if (webcamEvent is null)
            return;

        _selectedWebcamLayoutEventId = interaction.EventId;
        _webcamLayoutTimelineDragEventId = interaction.EventId;
        _webcamLayoutTimelineDragMode = interaction.Mode;
        _webcamLayoutTimelineDragStartPoint = e.GetCurrentPoint(WebcamLayoutTimelineCanvas).Position;
        _webcamLayoutTimelineDragOriginalStartMs = webcamEvent.EditedStartMs;
        _webcamLayoutTimelineDragOriginalEndMs = webcamEvent.EditedEndMs;
        _webcamLayoutTimelinePreviewStartMs = webcamEvent.EditedStartMs;
        _webcamLayoutTimelinePreviewEndMs = webcamEvent.EditedEndMs;
        _isWebcamLayoutTimelineDragging = true;
        WebcamLayoutTimelineCanvas.CapturePointer(e.Pointer);
        RefreshWebcamLayoutUi();
        e.Handled = true;
    }

    private void OnCursorVisibilityTimelineInteractionPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_sessionData is null || sender is not FrameworkElement element)
            return;

        CursorVisibilityTimelineInteraction interaction = element.Tag is CursorVisibilityTimelineInteraction directInteraction
            ? directInteraction
            : element.Parent is FrameworkElement parent && parent.Tag is CursorVisibilityTimelineInteraction parentInteraction
                ? parentInteraction
                : default;
        if (string.IsNullOrWhiteSpace(interaction.RangeId))
            return;

        CursorVisibilityRange? range = _sessionData.CursorVisibility.Ranges
            .FirstOrDefault(candidate => string.Equals(candidate.Id, interaction.RangeId, StringComparison.Ordinal));
        if (range is null)
            return;

        _selectedCursorVisibilityRangeId = interaction.RangeId;
        _cursorVisibilityTimelineDragRangeId = interaction.RangeId;
        _cursorVisibilityTimelineDragMode = interaction.Mode;
        _cursorVisibilityTimelineDragStartPoint = e.GetCurrentPoint(CursorVisibilityTimelineCanvas).Position;
        _cursorVisibilityTimelineDragOriginalStartMs = range.EditedStartMs;
        _cursorVisibilityTimelineDragOriginalEndMs = range.EditedEndMs;
        _cursorVisibilityTimelinePreviewStartMs = range.EditedStartMs;
        _cursorVisibilityTimelinePreviewEndMs = range.EditedEndMs;
        _isCursorVisibilityTimelineDragging = true;
        CursorVisibilityTimelineCanvas.CapturePointer(e.Pointer);
        RefreshCursorVisibilityUi();
        e.Handled = true;
    }

    private void OnSegmentVolumeTimelineInteractionPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_sessionData is null || sender is not FrameworkElement element)
            return;

        SegmentVolumeTimelineInteraction interaction = element.Tag is SegmentVolumeTimelineInteraction directInteraction
            ? directInteraction
            : element.Parent is FrameworkElement parent && parent.Tag is SegmentVolumeTimelineInteraction parentInteraction
                ? parentInteraction
                : default;
        if (string.IsNullOrWhiteSpace(interaction.RangeId))
            return;

        SegmentVolumeRange? range = _sessionData.SegmentVolume.Ranges
            .FirstOrDefault(candidate => string.Equals(candidate.Id, interaction.RangeId, StringComparison.Ordinal));
        if (range is null)
            return;

        _selectedSegmentVolumeRangeId = interaction.RangeId;
        _segmentVolumeTimelineDragRangeId = interaction.RangeId;
        _segmentVolumeTimelineDragMode = interaction.Mode;
        _segmentVolumeTimelineDragStartPoint = e.GetCurrentPoint(SegmentVolumeTimelineCanvas).Position;
        _segmentVolumeTimelineDragOriginalStartMs = range.EditedStartMs;
        _segmentVolumeTimelineDragOriginalEndMs = range.EditedEndMs;
        _segmentVolumeTimelinePreviewStartMs = range.EditedStartMs;
        _segmentVolumeTimelinePreviewEndMs = range.EditedEndMs;
        _isSegmentVolumeTimelineDragging = true;
        SegmentVolumeTimelineCanvas.CapturePointer(e.Pointer);
        RefreshSegmentVolumeUi();
        e.Handled = true;
    }

    private ManualZoomRegion? GetSelectedManualZoomRegion()
    {
        if (_sessionData?.ManualZoom is null || _selectedManualZoomRegionId is null)
            return null;

        return _sessionData.ManualZoom.Regions
            .FirstOrDefault(region => string.Equals(region.Id, _selectedManualZoomRegionId, StringComparison.Ordinal));
    }

    private WebcamLayoutEvent? GetSelectedWebcamLayoutEvent()
    {
        if (_sessionData?.WebcamLayout is null || _selectedWebcamLayoutEventId is null)
            return null;

        return _sessionData.WebcamLayout.Events
            .FirstOrDefault(webcamEvent => string.Equals(webcamEvent.Id, _selectedWebcamLayoutEventId, StringComparison.Ordinal));
    }

    private CursorVisibilityRange? GetSelectedCursorVisibilityRange()
    {
        if (_sessionData?.CursorVisibility is null || _selectedCursorVisibilityRangeId is null)
            return null;

        return _sessionData.CursorVisibility.Ranges
            .FirstOrDefault(range => string.Equals(range.Id, _selectedCursorVisibilityRangeId, StringComparison.Ordinal));
    }

    private SegmentVolumeRange? GetSelectedSegmentVolumeRange()
    {
        if (_sessionData?.SegmentVolume is null || _selectedSegmentVolumeRangeId is null)
            return null;

        return _sessionData.SegmentVolume.Ranges
            .FirstOrDefault(range => string.Equals(range.Id, _selectedSegmentVolumeRangeId, StringComparison.Ordinal));
    }

    private void UpdateManualZoomOverlay()
    {
        if (IsCropPreviewEditModeActive())
        {
            ManualZoomOverlayCanvas.Visibility = Visibility.Collapsed;
            return;
        }

        ManualZoomRegion? selectedRegion = GetSelectedManualZoomRegion();
        if (selectedRegion is null || _sessionData is null || PreviewImage.Visibility != Visibility.Visible)
        {
            ManualZoomOverlayCanvas.Visibility = Visibility.Collapsed;
            return;
        }

        if (!TryGetManualZoomPreviewLayout(out ManualZoomPreviewLayout layout))
        {
            ManualZoomOverlayCanvas.Visibility = Visibility.Collapsed;
            return;
        }

        ManualZoomFrameRect overlayRect = _isManualZoomOverlayDragging && _manualZoomOverlayPreviewRect.HasValue
            ? _manualZoomOverlayPreviewRect.Value
            : new ManualZoomFrameRect(selectedRegion.Left, selectedRegion.Top, selectedRegion.Width, selectedRegion.Height);

        double overlayLeft = layout.OffsetX + (overlayRect.Left * layout.Width);
        double overlayTop = layout.OffsetY + (overlayRect.Top * layout.Height);
        double overlayWidth = overlayRect.Width * layout.Width;
        double overlayHeight = overlayRect.Height * layout.Height;

        ManualZoomOverlayCanvas.Width = PreviewSurfaceGrid.ActualWidth;
        ManualZoomOverlayCanvas.Height = PreviewSurfaceGrid.ActualHeight;
        ManualZoomOverlayBorder.Width = overlayWidth;
        ManualZoomOverlayBorder.Height = overlayHeight;
        Canvas.SetLeft(ManualZoomOverlayBorder, overlayLeft);
        Canvas.SetTop(ManualZoomOverlayBorder, overlayTop);
        PositionManualZoomOverlayHandle(ManualZoomOverlayHandleTopLeft, overlayLeft, overlayTop);
        PositionManualZoomOverlayHandle(ManualZoomOverlayHandleTopRight, overlayLeft + overlayWidth, overlayTop);
        PositionManualZoomOverlayHandle(ManualZoomOverlayHandleBottomLeft, overlayLeft, overlayTop + overlayHeight);
        PositionManualZoomOverlayHandle(ManualZoomOverlayHandleBottomRight, overlayLeft + overlayWidth, overlayTop + overlayHeight);
        ManualZoomOverlayCanvas.Visibility = Visibility.Visible;
    }

    private void BeginManualZoomOverlayDrag(PointerRoutedEventArgs e, ManualZoomOverlayDragMode dragMode)
    {
        ManualZoomRegion? selectedRegion = GetSelectedManualZoomRegion();
        if (selectedRegion is null)
            return;

        _manualZoomOverlayDragMode = dragMode;
        _manualZoomOverlayDragStartPoint = e.GetCurrentPoint(ManualZoomOverlayCanvas).Position;
        _manualZoomOverlayDragOriginalRect = new ManualZoomFrameRect(
            selectedRegion.Left,
            selectedRegion.Top,
            selectedRegion.Width,
            selectedRegion.Height);
        _manualZoomOverlayPreviewRect = _manualZoomOverlayDragOriginalRect;
        _isManualZoomOverlayDragging = true;
        ManualZoomOverlayCanvas.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void EndManualZoomTimelineDrag()
    {
        _isManualZoomTimelineDragging = false;
        _manualZoomTimelineDragRegionId = null;
        _manualZoomTimelineDragMode = ManualZoomTimelineDragMode.None;
        _manualZoomTimelinePreviewStartMs = null;
        _manualZoomTimelinePreviewEndMs = null;
        ManualZoomTimelineCanvas.ReleasePointerCaptures();
        RenderManualZoomTimeline();
    }

    private void EndWebcamLayoutTimelineDrag()
    {
        _isWebcamLayoutTimelineDragging = false;
        _webcamLayoutTimelineDragEventId = null;
        _webcamLayoutTimelineDragMode = WebcamLayoutTimelineDragMode.None;
        _webcamLayoutTimelinePreviewStartMs = null;
        _webcamLayoutTimelinePreviewEndMs = null;
        _webcamLayoutTimelineDragOriginalStartMs = 0;
        _webcamLayoutTimelineDragOriginalEndMs = 0;
        WebcamLayoutTimelineCanvas.ReleasePointerCaptures();
        RenderWebcamLayoutTimeline();
    }

    private void EndCursorVisibilityTimelineDrag()
    {
        _isCursorVisibilityTimelineDragging = false;
        _cursorVisibilityTimelineDragRangeId = null;
        _cursorVisibilityTimelineDragMode = CursorVisibilityTimelineDragMode.None;
        _cursorVisibilityTimelinePreviewStartMs = null;
        _cursorVisibilityTimelinePreviewEndMs = null;
        _cursorVisibilityTimelineDragOriginalStartMs = 0;
        _cursorVisibilityTimelineDragOriginalEndMs = 0;
        CursorVisibilityTimelineCanvas.ReleasePointerCaptures();
        RenderCursorVisibilityTimeline();
    }

    private void EndSegmentVolumeTimelineDrag()
    {
        _isSegmentVolumeTimelineDragging = false;
        _segmentVolumeTimelineDragRangeId = null;
        _segmentVolumeTimelineDragMode = SegmentVolumeTimelineDragMode.None;
        _segmentVolumeTimelinePreviewStartMs = null;
        _segmentVolumeTimelinePreviewEndMs = null;
        _segmentVolumeTimelineDragOriginalStartMs = 0;
        _segmentVolumeTimelineDragOriginalEndMs = 0;
        SegmentVolumeTimelineCanvas.ReleasePointerCaptures();
        RenderSegmentVolumeTimeline();
    }

    private void EndManualZoomOverlayDrag()
    {
        _isManualZoomOverlayDragging = false;
        _manualZoomOverlayDragMode = ManualZoomOverlayDragMode.None;
        _manualZoomOverlayPreviewRect = null;
        _manualZoomOverlayDragOriginalRect = default;
        ManualZoomOverlayCanvas.ReleasePointerCaptures();
        UpdateManualZoomOverlay();
    }

    private bool TryGetManualZoomPreviewLayout(out ManualZoomPreviewLayout layout)
    {
        layout = default;
        if (_sessionData is null)
            return false;

        double hostWidth = PreviewSurfaceGrid.ActualWidth;
        double hostHeight = PreviewSurfaceGrid.ActualHeight;
        if (hostWidth <= 1 || hostHeight <= 1 || _sessionData.Metadata.Width <= 0 || _sessionData.Metadata.Height <= 0)
            return false;

        double scale = Math.Min(hostWidth / _sessionData.Metadata.Width, hostHeight / _sessionData.Metadata.Height);
        double renderedWidth = _sessionData.Metadata.Width * scale;
        double renderedHeight = _sessionData.Metadata.Height * scale;
        double offsetX = (hostWidth - renderedWidth) / 2.0;
        double offsetY = (hostHeight - renderedHeight) / 2.0;
        layout = new ManualZoomPreviewLayout(offsetX, offsetY, renderedWidth, renderedHeight);
        return true;
    }

    private bool IsCropPreviewEditModeActive()
        => CropToggle.IsOn && CropEditOverlayToggle.IsChecked != false;

    private OutputRectF GetActiveCropRect()
    {
        CropRegionSettings settings = _currentSettings.CropRegion ?? new CropRegionSettings();
        if (!settings.Enabled)
            return new OutputRectF(0f, 0f, 1f, 1f);

        return SourceViewportMapper.ResolveNormalizedViewport(settings);
    }

    private async Task CommitCropRectAsync(OutputRectF rect)
    {
        _isSyncingSettingsUi = true;
        try
        {
            CropLeftBox.Value = Math.Round(rect.Left * 100.0, 2);
            CropTopBox.Value = Math.Round(rect.Top * 100.0, 2);
            CropWidthBox.Value = Math.Round(rect.Width * 100.0, 2);
            CropHeightBox.Value = Math.Round(rect.Height * 100.0, 2);
        }
        finally
        {
            _isSyncingSettingsUi = false;
        }

        CaptureSettingsFromControls(trackPresetDirty: true);
        RefreshDisplayState();
        PausePreviewPlayback();
        InvalidatePreviewPlaybackSession();
        RequestStillPreview(PlayheadSlider.Value * 1000.0);
    }

    private void UpdateCropPixelReadout()
    {
        if (_sessionData is null)
        {
            CropPixelReadoutText.Text = "Crop viewport: full frame";
            return;
        }

        CropRegionSettings cropRegion = _currentSettings.CropRegion ?? new CropRegionSettings();
        OutputRectF rect = SourceViewportMapper.ResolvePixelViewport(
            _sessionData.Metadata.Width,
            _sessionData.Metadata.Height,
            cropRegion);

        bool isFullFrame = !cropRegion.Enabled
            || (cropRegion.Enabled && cropRegion.IsFullFrame());

        CropPixelReadoutText.Text = isFullFrame
            ? $"Crop viewport: full frame ({_sessionData.Metadata.Width} x {_sessionData.Metadata.Height}px)"
            : $"Crop viewport: {MathF.Round(rect.Left)},{MathF.Round(rect.Top)} - {MathF.Round(rect.Right)},{MathF.Round(rect.Bottom)} ({MathF.Round(rect.Width)} x {MathF.Round(rect.Height)}px)";
    }

    private void UpdateRecordedAreaPresetNote()
    {
        if (_sessionData is null)
        {
            RecordedAreaPresetText.Text = string.Empty;
            RecordedAreaPresetText.Visibility = Visibility.Collapsed;
            return;
        }

        if (_sessionData.RecordingCaptureIntent is not null && _sessionData.RecordingRegion is not null)
        {
            RecordedAreaPresetText.Text =
                $"Region-mode preset: {_sessionData.RecordingRegion.Left},{_sessionData.RecordingRegion.Top} - {_sessionData.RecordingRegion.Right},{_sessionData.RecordingRegion.Bottom} ({_sessionData.RecordingRegion.Width} x {_sessionData.RecordingRegion.Height}px). This build recorded the full display and seeded Crop from the selected region. Clear Crop to show the full recorded display.";
            RecordedAreaPresetText.Visibility = Visibility.Visible;
            return;
        }

        if (_sessionData.RecordingRegion is null)
        {
            RecordedAreaPresetText.Text = string.Empty;
            RecordedAreaPresetText.Visibility = Visibility.Collapsed;
            return;
        }

        RecordedAreaPresetText.Text =
            $"Recorded-area preset: {_sessionData.RecordingRegion.Left},{_sessionData.RecordingRegion.Top} - {_sessionData.RecordingRegion.Right},{_sessionData.RecordingRegion.Bottom} ({_sessionData.RecordingRegion.Width} x {_sessionData.RecordingRegion.Height}px). Clear Crop to show the full recorded display.";
        RecordedAreaPresetText.Visibility = Visibility.Visible;
    }

    private void UpdateCropOverlay()
    {
        if (!IsCropPreviewEditModeActive() || PreviewImage.Visibility != Visibility.Visible)
        {
            CropOverlayCanvas.Visibility = Visibility.Collapsed;
            return;
        }

        if (!TryGetManualZoomPreviewLayout(out ManualZoomPreviewLayout layout))
        {
            CropOverlayCanvas.Visibility = Visibility.Collapsed;
            return;
        }

        OutputRectF cropRect = _isCropOverlayDragging && _cropOverlayPreviewRect.HasValue
            ? _cropOverlayPreviewRect.Value
            : GetActiveCropRect();

        double overlayLeft = layout.OffsetX + (cropRect.Left * layout.Width);
        double overlayTop = layout.OffsetY + (cropRect.Top * layout.Height);
        double overlayWidth = cropRect.Width * layout.Width;
        double overlayHeight = cropRect.Height * layout.Height;

        CropOverlayCanvas.Width = PreviewSurfaceGrid.ActualWidth;
        CropOverlayCanvas.Height = PreviewSurfaceGrid.ActualHeight;
        CropOverlayBorder.Width = overlayWidth;
        CropOverlayBorder.Height = overlayHeight;
        Canvas.SetLeft(CropOverlayBorder, overlayLeft);
        Canvas.SetTop(CropOverlayBorder, overlayTop);
        PositionManualZoomOverlayHandle(CropOverlayHandleTopLeft, overlayLeft, overlayTop);
        PositionManualZoomOverlayHandle(CropOverlayHandleTopRight, overlayLeft + overlayWidth, overlayTop);
        PositionManualZoomOverlayHandle(CropOverlayHandleBottomLeft, overlayLeft, overlayTop + overlayHeight);
        PositionManualZoomOverlayHandle(CropOverlayHandleBottomRight, overlayLeft + overlayWidth, overlayTop + overlayHeight);
        CropOverlayCanvas.Visibility = Visibility.Visible;
    }

    private void BeginCropOverlayDrag(PointerRoutedEventArgs e, CropOverlayDragMode dragMode)
    {
        _cropOverlayDragMode = dragMode;
        _cropOverlayDragStartPoint = e.GetCurrentPoint(CropOverlayCanvas).Position;
        _cropOverlayDragOriginalRect = GetActiveCropRect();
        _cropOverlayPreviewRect = _cropOverlayDragOriginalRect;
        _isCropOverlayDragging = true;
        CropOverlayCanvas.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void EndCropOverlayDrag()
    {
        _isCropOverlayDragging = false;
        _cropOverlayDragMode = CropOverlayDragMode.None;
        _cropOverlayPreviewRect = null;
        _cropOverlayDragOriginalRect = default;
        CropOverlayCanvas.ReleasePointerCaptures();
        UpdateCropOverlay();
    }

    private OutputRectF MoveCropOverlayRect(OutputRectF rect, double deltaX, double deltaY)
    {
        double width = rect.Width;
        double height = rect.Height;
        double left = Math.Clamp(rect.Left + deltaX, 0, 1 - width);
        double top = Math.Clamp(rect.Top + deltaY, 0, 1 - height);
        return new OutputRectF((float)left, (float)top, (float)(left + width), (float)(top + height));
    }

    private OutputRectF ResizeCropOverlayRect(OutputRectF rect, CropOverlayDragMode dragMode, double deltaX, double deltaY)
    {
        double left = rect.Left;
        double top = rect.Top;
        double right = rect.Right;
        double bottom = rect.Bottom;

        switch (dragMode)
        {
            case CropOverlayDragMode.ResizeTopLeft:
                left += deltaX;
                top += deltaY;
                break;
            case CropOverlayDragMode.ResizeTopRight:
                right += deltaX;
                top += deltaY;
                break;
            case CropOverlayDragMode.ResizeBottomLeft:
                left += deltaX;
                bottom += deltaY;
                break;
            case CropOverlayDragMode.ResizeBottomRight:
                right += deltaX;
                bottom += deltaY;
                break;
        }

        return NormalizeCropRect(new OutputRectF((float)left, (float)top, (float)right, (float)bottom));
    }

    private OutputRectF NormalizeCropRect(OutputRectF rect)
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

    private static bool AreEquivalent(OutputRectF left, OutputRectF right)
        => Math.Abs(left.Left - right.Left) < 0.0001f
        && Math.Abs(left.Top - right.Top) < 0.0001f
        && Math.Abs(left.Right - right.Right) < 0.0001f
        && Math.Abs(left.Bottom - right.Bottom) < 0.0001f;

    private void PositionManualZoomOverlayHandle(FrameworkElement handle, double centerX, double centerY)
    {
        Canvas.SetLeft(handle, centerX - (handle.Width / 2.0));
        Canvas.SetTop(handle, centerY - (handle.Height / 2.0));
    }

    private ManualZoomFrameRect MoveManualZoomFrameRect(ManualZoomFrameRect rect, double deltaX, double deltaY)
    {
        double left = Math.Clamp(rect.Left + deltaX, 0, 1 - rect.Width);
        double top = Math.Clamp(rect.Top + deltaY, 0, 1 - rect.Height);
        return new ManualZoomFrameRect((float)left, (float)top, rect.Width, rect.Height);
    }

    private ManualZoomFrameRect ResizeManualZoomFrameRect(ManualZoomFrameRect rect, ManualZoomOverlayDragMode dragMode, double deltaX, double deltaY)
    {
        double left = rect.Left;
        double top = rect.Top;
        double right = rect.Left + rect.Width;
        double bottom = rect.Top + rect.Height;

        double anchorX;
        double anchorY;
        double movingX;
        double movingY;
        int xDirection;
        int yDirection;

        switch (dragMode)
        {
            case ManualZoomOverlayDragMode.ResizeTopLeft:
                anchorX = right;
                anchorY = bottom;
                movingX = left + deltaX;
                movingY = top + deltaY;
                xDirection = -1;
                yDirection = -1;
                break;
            case ManualZoomOverlayDragMode.ResizeTopRight:
                anchorX = left;
                anchorY = bottom;
                movingX = right + deltaX;
                movingY = top + deltaY;
                xDirection = 1;
                yDirection = -1;
                break;
            case ManualZoomOverlayDragMode.ResizeBottomLeft:
                anchorX = right;
                anchorY = top;
                movingX = left + deltaX;
                movingY = bottom + deltaY;
                xDirection = -1;
                yDirection = 1;
                break;
            case ManualZoomOverlayDragMode.ResizeBottomRight:
                anchorX = left;
                anchorY = top;
                movingX = right + deltaX;
                movingY = bottom + deltaY;
                xDirection = 1;
                yDirection = 1;
                break;
            default:
                return rect;
        }

        const double minimumFrameWidth = 0.12;
        double aspectRatio = GetManualZoomSourceAspectRatio();
        double rawWidth = Math.Max(minimumFrameWidth, Math.Abs(movingX - anchorX));
        double rawHeight = Math.Max(minimumFrameWidth / aspectRatio, Math.Abs(movingY - anchorY));
        double width = rawWidth;
        double height = width / aspectRatio;
        if (height > rawHeight)
        {
            height = rawHeight;
            width = height * aspectRatio;
        }

        double maxWidth = xDirection < 0 ? anchorX : 1 - anchorX;
        double maxHeight = yDirection < 0 ? anchorY : 1 - anchorY;
        double scale = Math.Min(
            1,
            Math.Min(
                maxWidth / Math.Max(width, 0.0001),
                maxHeight / Math.Max(height, 0.0001)));
        width *= scale;
        height *= scale;

        width = Math.Max(minimumFrameWidth, width);
        height = Math.Max(minimumFrameWidth / aspectRatio, height);

        double newLeft = xDirection < 0 ? anchorX - width : anchorX;
        double newTop = yDirection < 0 ? anchorY - height : anchorY;
        return NormalizeManualZoomFrameRect(new ManualZoomFrameRect((float)newLeft, (float)newTop, (float)width, (float)height));
    }

    private ManualZoomFrameRect NormalizeManualZoomFrameRect(ManualZoomFrameRect rect)
    {
        double aspectRatio = GetManualZoomSourceAspectRatio();
        const double minimumFrameWidth = 0.12;
        double width = Math.Clamp(rect.Width, minimumFrameWidth, 1);
        double height = Math.Clamp(width / aspectRatio, minimumFrameWidth / aspectRatio, 1);

        if (height > 1)
        {
            height = 1;
            width = Math.Clamp(height * aspectRatio, minimumFrameWidth, 1);
        }

        if (width > 1)
        {
            width = 1;
            height = Math.Clamp(width / aspectRatio, minimumFrameWidth / aspectRatio, 1);
        }

        double left = Math.Clamp(rect.Left, 0, 1 - width);
        double top = Math.Clamp(rect.Top, 0, 1 - height);
        return new ManualZoomFrameRect((float)left, (float)top, (float)width, (float)height);
    }

    private double GetManualZoomSourceAspectRatio()
    {
        if (_sessionData is null || _sessionData.Metadata.Width <= 0 || _sessionData.Metadata.Height <= 0)
            return 16.0 / 9.0;

        return _sessionData.Metadata.Width / (double)_sessionData.Metadata.Height;
    }

    private static bool AreEquivalent(ManualZoomFrameRect left, ManualZoomFrameRect right)
        => Math.Abs(left.Left - right.Left) < 0.0001
        && Math.Abs(left.Top - right.Top) < 0.0001
        && Math.Abs(left.Width - right.Width) < 0.0001
        && Math.Abs(left.Height - right.Height) < 0.0001;

    private void SyncOutputSizeControlsFromCurrentSettings()
    {
        OutputSizeSelection selection = DetermineOutputSizeSelection(_currentSettings);
        OutputSizeCombo.SelectedIndex = (int)selection;

        OutputDimensions dimensions = selection switch
        {
            OutputSizeSelection.PlatformDefault => new(
                Math.Max(240, _currentSettings.OutputWidth > 0 ? _currentSettings.OutputWidth : 1920),
                Math.Max(240, _currentSettings.OutputHeight > 0 ? _currentSettings.OutputHeight : 1080)),
            _ => GetOutputDimensionsForSelection(selection) ?? new(
                Math.Max(240, _currentSettings.OutputWidth),
                Math.Max(240, _currentSettings.OutputHeight)),
        };

        OutputWidthBox.Value = dimensions.Width;
        OutputHeightBox.Value = dimensions.Height;
    }

    private static OutputSizeSelection DetermineOutputSizeSelection(ExportSettings settings)
    {
        if (settings.PlatformExportPreset != PlatformExportPreset.Custom
            || settings.OutputWidth <= 0
            || settings.OutputHeight <= 0)
        {
            return OutputSizeSelection.PlatformDefault;
        }

        foreach (OutputSizeSelection selection in Enum.GetValues<OutputSizeSelection>())
        {
            OutputDimensions? dimensions = GetOutputDimensionsForSelection(selection);
            if (dimensions is not null
                && dimensions.Value.Width == settings.OutputWidth
                && dimensions.Value.Height == settings.OutputHeight)
            {
                return selection;
            }
        }

        return OutputSizeSelection.Custom;
    }

    private bool TryGetSelectedOutputDimensions(out OutputDimensions dimensions)
    {
        OutputSizeSelection selection = (OutputSizeSelection)OutputSizeCombo.SelectedIndex;
        OutputDimensions? presetDimensions = GetOutputDimensionsForSelection(selection);
        if (presetDimensions is not null)
        {
            dimensions = presetDimensions.Value;
            return true;
        }

        if (selection == OutputSizeSelection.Custom)
        {
            dimensions = new(
                NormalizeOutputDimensionValue(OutputWidthBox.Value, 1920),
                NormalizeOutputDimensionValue(OutputHeightBox.Value, 1080));
            return true;
        }

        dimensions = default;
        return false;
    }

    private static OutputDimensions? GetOutputDimensionsForSelection(OutputSizeSelection selection)
        => selection switch
        {
            OutputSizeSelection.Landscape1080p => new OutputDimensions(1920, 1080),
            OutputSizeSelection.Square1080 => new OutputDimensions(1080, 1080),
            OutputSizeSelection.Portrait4x5 => new OutputDimensions(1080, 1350),
            OutputSizeSelection.Vertical1080x1920 => new OutputDimensions(1080, 1920),
            _ => null,
        };

    private static int NormalizeOutputDimensionValue(double value, int fallback)
    {
        if (!double.IsFinite(value) || value < 240)
            return fallback;

        return Math.Max(240, (int)Math.Round(value));
    }

    private void ApplySelectedPlatformPreset()
    {
        var preset = (PlatformExportPreset)PlatformPresetCombo.SelectedIndex;
        if (preset == PlatformExportPreset.Custom)
        {
            _currentSettings.PlatformExportPreset = PlatformExportPreset.Custom;
            SyncOutputSizeControlsFromCurrentSettings();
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
            || ReferenceEquals(sender, BitrateSlider)
            || ReferenceEquals(sender, OutputSizeCombo)
            || ReferenceEquals(sender, OutputWidthBox)
            || ReferenceEquals(sender, OutputHeightBox))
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

        BackgroundImageControlsPanel.Visibility = BackgroundImageToggle.IsOn ? Visibility.Visible : Visibility.Collapsed;
        ClearBackgroundImageButton.IsEnabled = !string.IsNullOrWhiteSpace(BackgroundImagePathTextBox.Text);
        if (!TryParseHexColor(BackgroundColorTextBox.Text, out _))
            BackgroundColorTextBox.Header = "Hex Color (invalid)";
        else
            BackgroundColorTextBox.Header = "Hex Color";
        PaddingValueText.Text = $"{(int)PaddingSlider.Value} px";
        CornerValueText.Text = $"{(int)CornerRadiusSlider.Value} px";
        CursorScaleValueText.Text = $"{CursorScaleSlider.Value:F1}x";
        ZoomValueText.Text = $"{ZoomLevelSlider.Value:F1}x";
        ZoomAnimationStyleCombo.IsEnabled = ZoomToggle.IsOn;
        ZoomAnimationSpeedCombo.IsEnabled = ZoomToggle.IsOn;
        CropControlsPanel.Visibility = CropToggle.IsOn ? Visibility.Visible : Visibility.Collapsed;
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
        ClickIndicatorStyleCombo.IsEnabled = ClickIndicatorToggle.IsOn;
        ClearCustomCursorButton.IsEnabled = !string.IsNullOrWhiteSpace(CustomCursorImagePathTextBox.Text);
        CustomCursorHotspotCombo.IsEnabled = !string.IsNullOrWhiteSpace(CustomCursorImagePathTextBox.Text);
        MotionBlurModeCombo.IsEnabled = MotionBlurToggle.IsOn;
        MotionBlurIntensitySlider.IsEnabled = MotionBlurToggle.IsOn;
        MotionBlurValueText.Text = $"{MotionBlurIntensitySlider.Value * 100:F0}%";
        KeyboardHudDurationValueText.Text = $"{(int)KeyboardHudDurationSlider.Value} ms";
        WebcamSizeValueText.Text = $"{(int)WebcamSizeSlider.Value}%";
        WebcamFramingValueText.Text = $"{(int)WebcamFramingSlider.Value}%";
        GifFpsValueText.Text = $"{(int)GifFpsSlider.Value} fps";
        GifWidthValueText.Text = $"{(int)GifWidthSlider.Value} px";
        SystemAudioGainValueText.Text = $"{SystemAudioGainSlider.Value:F0}%";
        MicrophoneAudioGainValueText.Text = $"{MicrophoneAudioGainSlider.Value:F0}%";
        BackgroundMusicGainValueText.Text = $"{BackgroundMusicGainSlider.Value:F0}%";
        ClickSoundGainValueText.Text = $"{ClickSoundGainSlider.Value:F0}%";

        bool customPlatformPreset = PlatformPresetCombo.SelectedIndex == (int)PlatformExportPreset.Custom;
        OutputSizeSelection outputSizeSelection = (OutputSizeSelection)OutputSizeCombo.SelectedIndex;
        bool explicitOutputSize = customPlatformPreset && outputSizeSelection != OutputSizeSelection.PlatformDefault;
        bool manualOutputSize = customPlatformPreset && outputSizeSelection == OutputSizeSelection.Custom;
        OutputSizeCombo.IsEnabled = customPlatformPreset;
        OutputWidthBox.IsEnabled = manualOutputSize;
        OutputHeightBox.IsEnabled = manualOutputSize;
        OutputSizeHintText.Text = !customPlatformPreset
            ? "Uses the selected platform preset."
            : explicitOutputSize
                ? $"Uses an explicit {NormalizeOutputDimensionValue(OutputWidthBox.Value, 1920)} x {NormalizeOutputDimensionValue(OutputHeightBox.Value, 1080)} canvas."
                : "Uses the selected layout defaults.";

        GifSettingsSection.Visibility = isGif ? Visibility.Visible : Visibility.Collapsed;
        BitrateSection.Visibility = isGif ? Visibility.Collapsed : Visibility.Visible;
        AudioSection.Visibility = isGif ? Visibility.Collapsed : Visibility.Visible;
        BackgroundMusicControlsPanel.Visibility = BackgroundMusicToggle.IsOn ? Visibility.Visible : Visibility.Collapsed;
        FocusRegionControlsPanel.Visibility = FocusRegionToggle.IsOn ? Visibility.Visible : Visibility.Collapsed;
        ContentMaskControlsPanel.Visibility = ContentMaskToggle.IsOn ? Visibility.Visible : Visibility.Collapsed;
        ExportBtn.Content = isGif ? "Export GIF" : "Export Video";

        SystemAudioGainSlider.IsEnabled = SystemAudioToggle.IsOn && SystemAudioToggle.IsEnabled;
        MicrophoneAudioGainSlider.IsEnabled = MicrophoneAudioToggle.IsOn && MicrophoneAudioToggle.IsEnabled;
        BackgroundMusicGainSlider.IsEnabled = !isGif && BackgroundMusicToggle.IsOn;
        ClickSoundGainSlider.IsEnabled = !isGif && ClickSoundsToggle.IsOn;
        SelectBackgroundMusicButton.IsEnabled = !isGif && BackgroundMusicToggle.IsOn;
        ClearBackgroundMusicButton.IsEnabled = !isGif
            && BackgroundMusicToggle.IsOn
            && !string.IsNullOrWhiteSpace(BackgroundMusicPathTextBox.Text);
        AudioPolishCombo.IsEnabled = !isGif
            && ((SystemAudioToggle.IsEnabled && SystemAudioToggle.IsOn)
            || (MicrophoneAudioToggle.IsEnabled && MicrophoneAudioToggle.IsOn)
            || BackgroundMusicToggle.IsOn
            || ClickSoundsToggle.IsOn);

        UpdateCropPixelReadout();
        UpdateRecordedAreaPresetNote();
        UpdateCropOverlay();
        UpdateOutputSummary();
        UpdateReusablePresetUiState();
        RefreshCommandPaletteIfOpen();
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
        RefreshCommandPaletteIfOpen();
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

    private async Task<bool> ConfirmOverwriteReusablePresetExportAsync(string fileName)
    {
        var dialog = new ContentDialog
        {
            Title = "Overwrite preset file",
            Content = $"Replace \"{fileName}\" with the selected reusable preset export?",
            PrimaryButtonText = "Replace",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot,
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async Task<ReusablePresetImportResolution> PromptForReusablePresetImportResolutionAsync(string presetName)
    {
        var dialog = new ContentDialog
        {
            Title = "Preset already exists",
            Content = $"A reusable preset named \"{presetName}\" already exists. Replace that preset or import this file as a copy?",
            PrimaryButtonText = "Replace Existing",
            SecondaryButtonText = "Import as Copy",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot,
        };

        ContentDialogResult result = await dialog.ShowAsync();
        return result switch
        {
            ContentDialogResult.Primary => ReusablePresetImportResolution.ReplaceExisting,
            ContentDialogResult.Secondary => ReusablePresetImportResolution.ImportAsCopy,
            _ => ReusablePresetImportResolution.Cancel,
        };
    }

    private async Task ShowPresetImportErrorAsync(Exception exception)
    {
        string title;
        string message;

        switch (exception)
        {
            case FileNotFoundException:
            case DirectoryNotFoundException:
            case UnauthorizedAccessException:
            case IOException:
                title = "Couldn't read preset file";
                message = exception.Message;
                break;
            case System.Text.Json.JsonException:
                title = "Preset file is not valid JSON";
                message = "The selected file could not be parsed as a portable preset.";
                break;
            case InvalidDataException invalidDataException when invalidDataException.Message.Contains("Unsupported preset schema version", StringComparison.OrdinalIgnoreCase):
                title = "Unsupported preset version";
                message = "This preset was created by a newer unsupported version.";
                break;
            case InvalidDataException:
                title = "Preset file is invalid";
                message = exception.Message;
                break;
            default:
                title = "Preset import failed";
                message = exception.Message;
                break;
        }

        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = "OK",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot,
        };

        await dialog.ShowAsync();
    }

    private void InitializePicker(object picker)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
    }

    private void ApplyBackgroundImageSelection(string? path, bool enableImageBackground)
    {
        bool previousSyncState = _isSyncingSettingsUi;
        _isSyncingSettingsUi = true;
        try
        {
            BackgroundImagePathTextBox.Text = path ?? string.Empty;
            BackgroundImageToggle.IsOn = enableImageBackground && !string.IsNullOrWhiteSpace(path);
        }
        finally
        {
            _isSyncingSettingsUi = previousSyncState;
        }

        CaptureSettingsFromControls(trackPresetDirty: true);
        RefreshDisplayState();
        PausePreviewPlayback();
        InvalidatePreviewPlaybackSession();
        RequestStillPreview(PlayheadSlider.Value * 1000.0);
    }

    private void ApplyCustomCursorSelection(string? path)
    {
        bool previousSyncState = _isSyncingSettingsUi;
        _isSyncingSettingsUi = true;
        try
        {
            CustomCursorImagePathTextBox.Text = path ?? string.Empty;
        }
        finally
        {
            _isSyncingSettingsUi = previousSyncState;
        }

        CaptureSettingsFromControls(trackPresetDirty: true);
        RefreshDisplayState();
        PausePreviewPlayback();
        InvalidatePreviewPlaybackSession();
        RequestStillPreview(PlayheadSlider.Value * 1000.0);
    }

    private void ApplyBackgroundMusicSelection(string? path)
    {
        bool previousSyncState = _isSyncingSettingsUi;
        _isSyncingSettingsUi = true;
        try
        {
            BackgroundMusicPathTextBox.Text = path ?? string.Empty;
            BackgroundMusicToggle.IsOn = !string.IsNullOrWhiteSpace(path);
        }
        finally
        {
            _isSyncingSettingsUi = previousSyncState;
        }

        CaptureSettingsFromControls(trackPresetDirty: true);
        RefreshDisplayState();
        PausePreviewPlayback();
        InvalidatePreviewPlaybackSession();
        RequestStillPreview(PlayheadSlider.Value * 1000.0);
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

    private static string BuildReusablePresetImportStatus(string actionLabel, string presetName, IReadOnlyList<string> warnings)
    {
        string status = $"{actionLabel} preset \"{presetName}\".";
        if (warnings.Count == 0)
            return status;

        return $"{status} {string.Join(" ", warnings)}";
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

    private void NormalizeCropControls()
    {
        double left = SanitizeNumberBoxValue(CropLeftBox.Value, 0.0, CropLeftBox.Minimum, CropLeftBox.Maximum);
        double top = SanitizeNumberBoxValue(CropTopBox.Value, 0.0, CropTopBox.Minimum, CropTopBox.Maximum);
        double width = SanitizeNumberBoxValue(CropWidthBox.Value, 100.0, CropWidthBox.Minimum, CropWidthBox.Maximum);
        double height = SanitizeNumberBoxValue(CropHeightBox.Value, 100.0, CropHeightBox.Minimum, CropHeightBox.Maximum);

        width = Math.Min(width, 100.0 - left);
        height = Math.Min(height, 100.0 - top);
        width = Math.Max(width, CropWidthBox.Minimum);
        height = Math.Max(height, CropHeightBox.Minimum);
        left = Math.Min(left, 100.0 - width);
        top = Math.Min(top, 100.0 - height);

        bool previousSyncState = _isSyncingSettingsUi;
        _isSyncingSettingsUi = true;
        try
        {
            CropLeftBox.Value = left;
            CropTopBox.Value = top;
            CropWidthBox.Value = width;
            CropHeightBox.Value = height;
        }
        finally
        {
            _isSyncingSettingsUi = previousSyncState;
        }
    }

    private static double SanitizeNumberBoxValue(double value, double fallback, double minimum, double maximum)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            value = fallback;

        return Math.Clamp(value, minimum, maximum);
    }

    private bool HasWebcamLayoutAuthoring
        => _sessionData?.Capabilities.SupportsContinuousWebcamVideo == true && _sessionData.Metadata.WebcamCaptured;

    private bool HasSegmentVolumeAuthoring
        => _sessionData?.Capabilities.SupportsContinuousSystemAudio == true
            || _sessionData?.Capabilities.SupportsContinuousMicAudio == true;

    private WebcamLayoutEvent? FindEnabledWebcamLayoutEventContaining(double timestampMs)
        => _sessionData?.WebcamLayout.Events.FirstOrDefault(webcamEvent =>
            webcamEvent.Enabled
            && timestampMs >= webcamEvent.EditedStartMs - 0.0001
            && timestampMs < webcamEvent.EditedEndMs + 0.0001);

    private static string FormatWebcamLayoutModeLabel(WebcamLayoutMode mode) => mode switch
    {
        WebcamLayoutMode.PictureInPicture => "PiP",
        WebcamLayoutMode.Hidden => "Hidden",
        WebcamLayoutMode.FullScreen => "FullScreen",
        _ => mode.ToString(),
    };

    private static string FormatSegmentVolumePercent(double gain)
        => $"{Math.Round(Math.Clamp(gain, 0.0, 2.0) * 100.0):0}%";

    private bool ShouldRefreshPreviewForSettingChange(object sender)
        => ReferenceEquals(sender, BackgroundColorTextBox)
        || ReferenceEquals(sender, BackgroundImageToggle)
        || ReferenceEquals(sender, BackgroundImageFitCombo)
        || ReferenceEquals(sender, CursorScaleSlider)
        || ReferenceEquals(sender, CursorSmoothingToggle)
        || ReferenceEquals(sender, ClickIndicatorToggle)
        || ReferenceEquals(sender, ClickIndicatorStyleCombo)
        || ReferenceEquals(sender, CursorIdleHideToggle)
        || ReferenceEquals(sender, CustomCursorHotspotCombo)
        || ReferenceEquals(sender, ZoomToggle)
        || ReferenceEquals(sender, ZoomLevelSlider)
        || ReferenceEquals(sender, ZoomAnimationStyleCombo)
        || ReferenceEquals(sender, ZoomAnimationSpeedCombo)
        || ReferenceEquals(sender, LayoutCombo)
        || ReferenceEquals(sender, OutputSizeCombo)
        || ReferenceEquals(sender, OutputWidthBox)
        || ReferenceEquals(sender, OutputHeightBox)
        || ReferenceEquals(sender, CropToggle)
        || ReferenceEquals(sender, CropEditOverlayToggle)
        || ReferenceEquals(sender, FocusRegionToggle)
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
        || ReferenceEquals(sender, ContentMaskOpacitySlider)
        || ReferenceEquals(sender, MotionBlurToggle)
        || ReferenceEquals(sender, MotionBlurModeCombo)
        || ReferenceEquals(sender, MotionBlurIntensitySlider)
        || ReferenceEquals(sender, WebcamPipToggle)
        || ReferenceEquals(sender, WebcamReactiveToggle)
        || ReferenceEquals(sender, WebcamShapeCombo)
        || ReferenceEquals(sender, WebcamPositionCombo)
        || ReferenceEquals(sender, WebcamSizeSlider)
        || ReferenceEquals(sender, WebcamFramingSlider);

    private bool ShouldRefreshAudioWaveformsForSettingChange(object sender)
        => ReferenceEquals(sender, SystemAudioToggle)
        || ReferenceEquals(sender, SystemAudioGainSlider)
        || ReferenceEquals(sender, MicrophoneAudioToggle)
        || ReferenceEquals(sender, MicrophoneAudioGainSlider)
        || ReferenceEquals(sender, BackgroundMusicToggle)
        || ReferenceEquals(sender, ClickSoundsToggle)
        || ReferenceEquals(sender, ClickSoundGainSlider)
        || ReferenceEquals(sender, AudioPolishCombo);

    private Task EnqueueOnUiThreadAsync(Action action)
    {
        var tcs = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                action();
                tcs.SetResult(null);
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        }))
        {
            tcs.SetException(new InvalidOperationException("Failed to enqueue UI work."));
        }

        return tcs.Task;
    }

    private static double ClampEditedMs(double editedMs, double editedDurationMs)
        => Math.Min(Math.Max(0, editedMs), editedDurationMs);

    private static bool RequiresBackwardPlaybackReset(double? lastRenderedEditedMs, double requestedEditedMs)
        => lastRenderedEditedMs.HasValue
        && requestedEditedMs + 0.01 < lastRenderedEditedMs.Value;

    private static string FormatHexColor(uint color)
        => $"#{color:X8}";

    private static bool TryParseHexColor(string? text, out uint color)
    {
        color = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        string normalized = text.Trim();
        if (normalized.StartsWith('#'))
            normalized = normalized[1..];

        if (normalized.Length == 6)
            normalized = $"FF{normalized}";

        return normalized.Length == 8
            && uint.TryParse(normalized, System.Globalization.NumberStyles.HexNumber, null, out color);
    }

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

    private void DisposePreviewAudioSession()
    {
        _previewAudioSession?.Dispose();
        _previewAudioSession = null;
    }
}
