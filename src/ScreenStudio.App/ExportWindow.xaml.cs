using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media.Imaging;
using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;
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
    private RecordingSessionData? _sessionData;
    private CancellationTokenSource? _cts;
    private bool _isExporting;
    private bool _ready;  // true once InitializeComponent has fully run
    private bool _timelineUiUpdating;
    private string? _sessionLoadError;

    public ExportWindow(string sessionDir)
    {
        _sessionDir = sessionDir;
        InitializeComponent();
        _ready = true;  // all named controls are now instantiated

        AppWindow.Resize(new Windows.Graphics.SizeInt32(1000, 680));
        Title = "ScreenStudio — Export";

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

        // Sync label text with initial slider values now that controls exist
        OnSettingChanged(this, EventArgs.Empty);

        if (_sessionLoadError is null)
        {
            _ = GeneratePreviewAsync();
        }
    }

    // ── Settings change handlers ──────────────────────────────────────────────

    private void OnSettingChanged(object sender, object e)
    {
        // Guard: events fire per-control during InitializeComponent before all elements exist
        if (!_ready) return;

        bool isGif = FormatCombo.SelectedIndex == 1;

        PaddingValueText.Text  = $"{(int)PaddingSlider.Value} px";
        CornerValueText.Text   = $"{(int)CornerRadiusSlider.Value} px";
        ZoomValueText.Text     = $"{ZoomLevelSlider.Value:F1}×";
        BitrateValueText.Text  = $"{(int)BitrateSlider.Value} Mbps";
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
        ExportBtn.Content = isGif ? "🎬  Export GIF" : "🎬  Export Video";

        SystemAudioGainSlider.IsEnabled = SystemAudioToggle.IsOn && SystemAudioToggle.IsEnabled;
        MicrophoneAudioGainSlider.IsEnabled = MicrophoneAudioToggle.IsOn && MicrophoneAudioToggle.IsEnabled;
        AudioPolishCombo.IsEnabled = !isGif
            && ((SystemAudioToggle.IsEnabled && SystemAudioToggle.IsOn)
            || (MicrophoneAudioToggle.IsEnabled && MicrophoneAudioToggle.IsOn));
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

    private async void OnPreviewHereClick(object sender, RoutedEventArgs e)
        => await GeneratePreviewAsync(PlayheadSlider.Value * 1000.0);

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

    // ── Preview generation ────────────────────────────────────────────────────

    private async Task GeneratePreviewAsync(double? editedMs = null)
    {
        try
        {
            if (_sessionData is null)
                return;

            var settings = BuildSettings();
            double targetEditedMs = editedMs ?? PlayheadSlider.Value * 1000.0;

            PreviewFrameResult result = await Task.Run(() =>
                PreviewFrameRenderer.Render(_sessionData, settings, targetEditedMs));

            DispatcherQueue.TryEnqueue(async () =>
            {
                var sbmp = new SoftwareBitmap(
                    BitmapPixelFormat.Bgra8, result.Width, result.Height,
                    BitmapAlphaMode.Premultiplied);
                sbmp.CopyFromBuffer(result.Pixels.AsBuffer());

                var source = new SoftwareBitmapSource();
                await source.SetBitmapAsync(sbmp);

                PreviewImage.Source = source;
                PreviewImage.Visibility = Visibility.Visible;
                PreviewPlaceholder.Visibility = Visibility.Collapsed;
            });
        }
        catch (Exception ex)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                PreviewPlaceholder.Text = $"Preview unavailable: {ex.Message}";
            });
        }
    }


    // ── Export ────────────────────────────────────────────────────────────────

    private async void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (_isExporting) return;

        // Pick output path via file save dialog
        var savePicker = new FileSavePicker();
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        WinRT.Interop.InitializeWithWindow.Initialize(savePicker, hwnd);

        bool isGif = FormatCombo.SelectedIndex == 1;
        savePicker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.VideosLibrary;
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
        if (file is null) return;

        // Begin export
        _isExporting = true;
        _cts = new CancellationTokenSource();

        ExportBtn.IsEnabled = false;
        CancelButton.IsEnabled = true;
        ExportProgress.Value = 0;
        ExportStatusText.Text = "Exporting…";

        try
        {
            var settings = BuildSettings();
            var pipeline = new ExportPipeline();

            var progress = new Progress<double>(p =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    ExportProgress.Value = p;
                    ExportStatusText.Text = $"Exporting… {p * 100:F0}%";
                });
            });

            await pipeline.ExportAsync(
                _sessionDir, file.Path, settings, progress, _cts.Token);

            ExportStatusText.Text = $"✅ Exported to: {file.Path}";
            ExportProgress.Value = 1;
        }
        catch (OperationCanceledException)
        {
            ExportStatusText.Text = "Export cancelled.";
            ExportProgress.Value = 0;
        }
        catch (Exception ex)
        {
            ExportStatusText.Text = $"❌ Export failed: {ex.Message}";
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

    private ExportSettings BuildSettings() => new ExportSettings
    {
        Padding = (int)PaddingSlider.Value,
        CornerRadius = (float)CornerRadiusSlider.Value,
        ZoomEnabled = ZoomToggle.IsOn,
        ZoomLevel = (float)ZoomLevelSlider.Value,
        ClickIndicatorEnabled = ClickIndicatorToggle.IsOn,
        CursorIdleHideEnabled = CursorIdleHideToggle.IsOn,
        MotionBlurEnabled = MotionBlurToggle.IsOn,
        MotionBlurIntensity = (float)MotionBlurIntensitySlider.Value,
        KeyboardHudEnabled = KeyboardHudToggle.IsOn,
        KeyboardHudDurationMs = (int)KeyboardHudDurationSlider.Value,
        WebcamPipEnabled  = WebcamPipToggle.IsOn,
        WebcamReactivePipEnabled = WebcamReactiveToggle.IsOn,
        WebcamShape       = WebcamShapeCombo.SelectedIndex == 0 ? WebcamShape.Circle : WebcamShape.RoundedRect,
        WebcamPosition    = (WebcamPosition)WebcamPositionCombo.SelectedIndex,
        WebcamSizePercent = (float)(WebcamSizeSlider.Value / 100.0),
        SystemAudioEnabled = SystemAudioToggle.IsOn,
        MicrophoneAudioEnabled = MicrophoneAudioToggle.IsOn,
        SystemAudioGain = (float)(SystemAudioGainSlider.Value / 100.0),
        MicrophoneAudioGain = (float)(MicrophoneAudioGainSlider.Value / 100.0),
        AudioPolishMode = (AudioPolishMode)AudioPolishCombo.SelectedIndex,
        OutputBitrateMbps = (int)BitrateSlider.Value,
        OutputFormat = FormatCombo.SelectedIndex == 1 ? ExportFormat.Gif : ExportFormat.Mp4,
        Gif = new GifExportSettings
        {
            Fps = (int)GifFpsSlider.Value,
            MaxWidth = (int)GifWidthSlider.Value,
            DitherMode = GifDitherMode.Bayer,
            LoopForever = true,
        },
    };

    private async Task ApplyTimelineEditAsync(Func<TimelineEditDocument, TimelineEditDocument> edit)
    {
        if (_sessionData is null)
            return;

        try
        {
            TimelineEditDocument updated = edit(_sessionData.TimelineEdits);
            updated.Save(_sessionDir);
            _sessionData.TimelineEdits = updated;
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

    private void RefreshAudioUi()
    {
        bool hasSystemAudio = _sessionData?.SystemAudioPath is not null;
        bool hasMicAudio = _sessionData?.MicAudioPath is not null;

        SystemAudioToggle.IsEnabled = hasSystemAudio;
        SystemAudioToggle.IsOn = hasSystemAudio;
        SystemAudioLabel.Text = hasSystemAudio ? "System Audio" : "System Audio (not recorded)";
        SystemAudioGainSlider.IsEnabled = hasSystemAudio;

        MicrophoneAudioToggle.IsEnabled = hasMicAudio;
        MicrophoneAudioToggle.IsOn = hasMicAudio;
        MicrophoneAudioLabel.Text = hasMicAudio ? "Microphone" : "Microphone (not recorded)";
        MicrophoneAudioGainSlider.IsEnabled = hasMicAudio;
    }
}
