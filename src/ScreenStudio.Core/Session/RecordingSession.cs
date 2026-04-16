using System.Collections.Concurrent;
using System.Diagnostics;
using ScreenStudio.Core.Audio;
using ScreenStudio.Core.Capture;
using ScreenStudio.Core.Clock;
using ScreenStudio.Core.Cursor;
using ScreenStudio.Core.Encoding;
using ScreenStudio.Core.Models;
using Windows.Graphics.Capture;
using Windows.Foundation;
using Windows.Graphics;

namespace ScreenStudio.Core.Session;

/// <summary>
/// Orchestrates all recording streams: screen capture, cursor tracking, click tracking,
/// system audio, and microphone audio. Start/Stop calls come from the UI thread.
/// Thread ownership is documented in the plan's thread architecture table.
/// </summary>
public sealed class RecordingSession : IDisposable
{
    private const string SingleSpanRuntimeId = "span-001";

    // Shared clock — started once, read by all threads
    private readonly HighResolutionClock _clock = new();
    private readonly RecordingLifecycleMarkerStore _lifecycleMarkerStore = new();

    // Stream components
    private ScreenCaptureEngine? _screenCapture;
    private CursorTracker? _cursorTracker;
    private ClickTracker? _clickTracker;
    private KeyboardTracker? _keyboardTracker;
    private WebcamCapture? _webcam;
    private SystemAudioCapture? _systemAudio;
    private MicrophoneCapture? _micAudio;
    private IVideoEncoder? _encoder;

    // Encoder pipeline
    private BlockingCollection<FrameData>? _frameQueue;
    private Task? _encoderTask;

    // Session state
    private string _outputDir = string.Empty;
    private DateTime _startTime;
    private bool _systemAudioCaptured;
    private bool _micAudioCaptured;
    private RecordingCaptureIntentContract? _recordingCaptureIntent;
    private RecordingRegionContract? _appliedRecordingRegion;
    private bool _selectedRegionAppliedToPrimaryMedia;
    private int _targetFps = 60;
    private int _bitrateBps = 20_000_000;

    public bool IsRecording { get; private set; }
    public int FrameCount   => _screenCapture?.FrameCount ?? 0;
    public TimeSpan Duration => _clock.Elapsed;
    public string OutputDirectory => _outputDir;

    /// <summary>Fires every 2nd frame for live preview. Raised on the WGC frame thread.</summary>
    public event Action<byte[], int, int>? PreviewFrameReady;

    /// <summary>
    /// Initializes all stream components. Call before StartRecording().
    /// MUST be called from an STA thread (UI thread) when webcamDeviceId is set.
    /// </summary>
    /// <param name="captureItem">The WGC item obtained from GraphicsCapturePicker.</param>
    /// <param name="targetFps">Target recording frame rate (default 60).</param>
    /// <param name="bitrateMbps">Video bitrate in Mbps (default 20).</param>
    /// <param name="outputBaseDir">Base directory for session folders. Defaults to ~/Videos/ScreenStudio.</param>
    /// <param name="webcamDeviceId">Device ID for webcam capture; null/empty to skip webcam.</param>
    public async Task InitializeAsync(
        GraphicsCaptureItem captureItem,
        int targetFps     = 60,
        int bitrateMbps   = 20,
        string outputBaseDir = "",
        string? webcamDeviceId = null)
    {
        // Create timestamped session output folder
        _outputDir = SessionStoragePaths.CreateTimestampedSessionDirectoryPath(outputBaseDir, DateTime.Now);
        Directory.CreateDirectory(_outputDir);

        // Frame queue: 120-frame bound (2 sec buffer at 60fps).
        // Gap-fill can enqueue multiple frames in a burst; 120 slots absorbs that
        // without dropping. Blocking Add() in ScreenCaptureEngine back-pressures
        // WGC rather than silently discarding frames.
        _frameQueue = new BlockingCollection<FrameData>(boundedCapacity: 120);
        _targetFps = targetFps;
        _bitrateBps = bitrateMbps * 1_000_000;

        // Screen capture engine
        _screenCapture = new ScreenCaptureEngine(_clock, _frameQueue, targetFps);
        _screenCapture.Initialize(captureItem);
        _screenCapture.PreviewFrameReady += (p, w, h) => PreviewFrameReady?.Invoke(p, w, h);

        // Cursor tracking
        _cursorTracker = new CursorTracker(_clock);
        _clickTracker  = new ClickTracker(_clock);
        _keyboardTracker = new KeyboardTracker(_clock);

        // Audio capture
        _systemAudio = new SystemAudioCapture(_clock);
        _micAudio    = new MicrophoneCapture(_clock);

        // Video encoder (FFmpegEncoder = Phase 1 production implementation)
        _encoder = new FFmpegEncoder();

        // Webcam capture (optional)
        if (!string.IsNullOrEmpty(webcamDeviceId))
        {
            _webcam = new WebcamCapture(_clock);
            try
            {
                await _webcam.InitializeAsync(
                    webcamDeviceId,
                    Path.Combine(_outputDir, SessionStoragePaths.WebcamVideoFileName),
                    targetFps: 30,
                    bitrateBps: 3_000_000);
            }
            catch (UnauthorizedAccessException)
            {
                // Camera permission denied — record without webcam
                _webcam.Dispose();
                _webcam = null;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[RecordingSession] Webcam init failed: {ex.Message}");
                _webcam?.Dispose();
                _webcam = null;
            }
        }

        // Start WGC immediately for live preview (no encoding yet — frames go to PreviewFrameReady only)
        _screenCapture.StartPreview();
    }

    /// <summary>
    /// Starts all streams. Call after InitializeAsync().
    /// Awaitable — webcam pipeline is started before the shared clock to ensure
    /// PTS=0 on the first webcam frame, eliminating startup-offset sync drift.
    /// </summary>
    public async Task StartRecordingAsync(
        ExportSettings? initialExportSettings = null,
        RecordingRegionContract? recordingRegion = null,
        RecordingCaptureIntentContract? recordingCaptureIntent = null)
    {
        if (IsRecording) return;

        _recordingCaptureIntent = recordingCaptureIntent?.Clone();
        _appliedRecordingRegion = ResolveAppliedRecordingRegion(recordingRegion, _recordingCaptureIntent);
        _selectedRegionAppliedToPrimaryMedia = _recordingCaptureIntent is not null && _appliedRecordingRegion is not null;
        _startTime = DateTime.UtcNow;
        _lifecycleMarkerStore.Save(_outputDir, new RecordingLifecycleMarker
        {
            State = RecordingLifecycleState.Starting,
            UpdatedUtc = DateTime.UtcNow,
            RecordingStartTimeUtc = _startTime,
        });

        if (initialExportSettings is not null || recordingRegion is not null)
        {
            var settingsDocument = new SessionProjectSettingsDocument
            {
                InitialExportSettings = initialExportSettings?.Clone() ?? new ExportSettings(),
                RecordingRegion = recordingRegion?.Clone(),
                RecordingCaptureIntent = recordingCaptureIntent?.Clone(),
            };
            settingsDocument.Save(_outputDir);
        }

        var writer = new SessionOutputWriter();
        SessionMediaSourcesDocument runtimeMediaSources = BuildRecordedMediaSources(includeWebcam: _webcam is not null);
        writer.WriteRecordingRuntime(
            Path.Combine(_outputDir, SessionStoragePaths.RecordingRuntimeFileName),
            BuildRecordingRuntimeDocument(
                runtimeMediaSources,
                RecordingRuntimeDocument.PendingFinalizeState,
                durationMs: null,
                _recordingCaptureIntent,
                _selectedRegionAppliedToPrimaryMedia));

        // Pre-warm webcam BEFORE starting the shared clock so that when
        // _nextFrameTicks is set inside StartCapturingAsync(), ElapsedTicks == 0.
        // This means webcam PTS aligns perfectly with screen PTS from frame 1.
        if (_webcam != null)
        {
            try
            {
                await _webcam.StartCapturingAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[RecordingSession] Webcam start failed: {ex.Message}");
                _webcam.Dispose();
                _webcam = null;
            }
        }

        // Start shared clock — all threads derive timestamps from this point
        _clock.Start();

        ConfigurePrimaryCaptureForRecording(_appliedRecordingRegion);
        _encoder!.Initialize(
            outputPath: Path.Combine(_outputDir, SessionStoragePaths.ScreenVideoFileName),
            width: _screenCapture!.CaptureSize.Width,
            height: _screenCapture.CaptureSize.Height,
            fps: _targetFps,
            bitrateBps: _bitrateBps);

        // Start encoder consumer on a dedicated background task
        _encoderTask = Task.Run(() =>
        {
            foreach (var frame in _frameQueue!.GetConsumingEnumerable())
                _encoder!.WriteFrame(frame);
        });

        // Transition capture from preview-only to full encoding
        // (WGC session is already running — just flip the encoding flag)
        _screenCapture!.BeginEncoding();

        // Start remaining producer streams
        _cursorTracker!.Start();
        _clickTracker!.Start();
        _keyboardTracker!.Start();
        // Webcam already started above (before clock) — not started again here
        _systemAudioCaptured = _systemAudio!.Start(Path.Combine(_outputDir, SessionStoragePaths.SystemAudioFileName));
        _micAudioCaptured    = _micAudio!.Start(Path.Combine(_outputDir, SessionStoragePaths.MicAudioFileName));

        IsRecording = true;
        _lifecycleMarkerStore.Save(_outputDir, new RecordingLifecycleMarker
        {
            State = RecordingLifecycleState.Recording,
            UpdatedUtc = DateTime.UtcNow,
            RecordingStartTimeUtc = _startTime,
        });
    }

    /// <summary>
    /// Stops all streams, finalizes the video file, and writes metadata JSON files.
    /// Awaitable — returns after ffmpeg finishes encoding.
    /// </summary>
    public async Task StopRecordingAsync()
    {
        if (!IsRecording) return;

        bool completedSuccessfully = false;

        _lifecycleMarkerStore.Save(_outputDir, new RecordingLifecycleMarker
        {
            State = RecordingLifecycleState.Finalizing,
            UpdatedUtc = DateTime.UtcNow,
            RecordingStartTimeUtc = _startTime,
        });

        try
        {
            // Stop all producers first
            _screenCapture!.StopCapture();
            _cursorTracker!.Stop();
            _clickTracker!.Stop();
            _keyboardTracker!.Stop();
            if (_webcam != null)
                await _webcam.StopAsync();   // must await before FinalizeFile() writes MP4
            _systemAudio!.Stop();
            _micAudio!.Stop();

            // Signal the encoder queue that no more frames are coming, then drain it
            _frameQueue!.CompleteAdding();
            if (_encoderTask is not null)
                await _encoderTask;

            // Flush and finalize the MP4 (waits for ffmpeg to finish)
            _encoder!.FinalizeFile();

            // Stop the shared clock
            _clock.Stop();

            // Write all metadata/event JSON files
            var writer = new SessionOutputWriter();
            SessionMediaSourcesDocument mediaSources = BuildRecordedMediaSources(includeWebcam: _webcam is not null);

            writer.WriteCursorEvents(
                Path.Combine(_outputDir, "cursor_events.json"),
                BuildPersistedCursorSamples(),
                _clock);

            writer.WriteClickEvents(
                Path.Combine(_outputDir, "click_events.json"),
                BuildPersistedClickEvents(),
                _clock);

            writer.WriteKeyboardEvents(
                Path.Combine(_outputDir, "keyboard_events.json"),
                _keyboardTracker!.Events,
                _clock);

            writer.WriteSessionMetadata(
                Path.Combine(_outputDir, SessionStoragePaths.SessionMetadataFileName),
                new SessionMetadata
                {
                    Width                        = _screenCapture.CaptureSize.Width,
                    Height                       = _screenCapture.CaptureSize.Height,
                    TargetFps                    = _targetFps,
                    TotalFrames                  = _screenCapture.FrameCount,
                    DroppedFrames                = _screenCapture.DroppedFrames,
                    DurationMs                   = _clock.Elapsed.TotalMilliseconds,
                    StartTimeUtc                 = _startTime,
                    SystemAudioStartOffsetTicks  = _systemAudio.StartOffsetTicks,
                    MicAudioStartOffsetTicks     = _micAudio.StartOffsetTicks,
                    ClockFrequency               = HighResolutionClock.Frequency,
                    SystemAudioCaptured          = _systemAudioCaptured,
                    MicAudioCaptured             = _micAudioCaptured,
                    KeyboardEventsCaptured       = true,
                    KeyboardTypingTelemetryCaptured = true,
                    WebcamCaptured               = _webcam != null,
                    WebcamWidth                  = _webcam?.Width  ?? 0,
                    WebcamHeight                 = _webcam?.Height ?? 0,
                    WebcamFps                    = _webcam != null ? 30 : 0,
                    WebcamStartOffsetTicks       = _webcam?.StartOffsetTicks ?? 0,
                });

            writer.WriteMediaSources(
                Path.Combine(_outputDir, SessionStoragePaths.MediaSourcesFileName),
                mediaSources);
            writer.WriteSessionCapabilities(
                Path.Combine(_outputDir, SessionStoragePaths.SessionCapabilitiesFileName),
                SessionMediaSourceResolver.CreateCapabilityDocument(mediaSources));
            writer.WriteRecordingRuntime(
                Path.Combine(_outputDir, SessionStoragePaths.RecordingRuntimeFileName),
                BuildRecordingRuntimeDocument(
                    mediaSources,
                    RecordingRuntimeDocument.FinalizedFinalizeState,
                    _clock.Elapsed.TotalMilliseconds,
                    _recordingCaptureIntent,
                    _selectedRegionAppliedToPrimaryMedia));

            completedSuccessfully = true;
        }
        finally
        {
            IsRecording = false;
            _recordingCaptureIntent = null;
            _appliedRecordingRegion = null;
            _selectedRegionAppliedToPrimaryMedia = false;

            if (!completedSuccessfully)
            {
                _clock.Stop();
            }
            else
            {
                _lifecycleMarkerStore.Delete(_outputDir);
            }
        }
    }

    private SessionMediaSourcesDocument BuildRecordedMediaSources(bool includeWebcam)
    {
        return SessionMediaSourceResolver.CreateRecordedSessionDocument(
            includeWebcam: includeWebcam,
            includeSystemAudio: _systemAudioCaptured,
            includeMicAudio: _micAudioCaptured);
    }

    private static RecordingRuntimeDocument BuildRecordingRuntimeDocument(
        SessionMediaSourcesDocument mediaSources,
        string finalizeState,
        double? durationMs,
        RecordingCaptureIntentContract? recordingCaptureIntent,
        bool selectedRegionAppliedToPrimaryMedia)
    {
        SessionMediaSource screenSource = mediaSources.Sources.First(source =>
            string.Equals(source.Role, SessionMediaSourceResolver.ScreenRole, StringComparison.OrdinalIgnoreCase));
        SessionMediaSource? webcamSource = mediaSources.Sources.FirstOrDefault(source =>
            string.Equals(source.Role, SessionMediaSourceResolver.WebcamRole, StringComparison.OrdinalIgnoreCase));
        SessionMediaSource? systemAudioSource = mediaSources.Sources.FirstOrDefault(source =>
            string.Equals(source.Role, SessionMediaSourceResolver.SystemAudioRole, StringComparison.OrdinalIgnoreCase));
        SessionMediaSource? micAudioSource = mediaSources.Sources.FirstOrDefault(source =>
            string.Equals(source.Role, SessionMediaSourceResolver.MicrophoneAudioRole, StringComparison.OrdinalIgnoreCase));

        return new RecordingRuntimeDocument
        {
            CaptureMode = selectedRegionAppliedToPrimaryMedia
                ? RecordingRuntimeDocument.RegionCaptureMode
                : RecordingRuntimeDocument.DisplayCaptureMode,
            RequestedCaptureMode = recordingCaptureIntent is null ? null : RecordingRuntimeDocument.RegionCaptureMode,
            SelectedRegionAppliedToPrimaryMedia = recordingCaptureIntent is null ? null : selectedRegionAppliedToPrimaryMedia,
            FinalizeState = finalizeState,
            Spans =
            [
                new RecordingRuntimeSpanDocument
                {
                    Id = SingleSpanRuntimeId,
                    StartOffsetMs = 0,
                    DurationMs = durationMs,
                    PrimaryVideoSourceId = screenSource.Id,
                    WebcamVideoSourceId = webcamSource?.Id,
                    SystemAudioSourceId = systemAudioSource?.Id,
                    MicrophoneAudioSourceId = micAudioSource?.Id,
                },
            ],
        };
    }

    private void ConfigurePrimaryCaptureForRecording(RecordingRegionContract? recordingRegion)
    {
        if (_screenCapture is null)
            throw new InvalidOperationException("Screen capture is not initialized.");

        if (recordingRegion is null)
        {
            _screenCapture.ClearCaptureRegion();
            return;
        }

        _screenCapture.ConfigureCaptureRegion(
            recordingRegion.Left,
            recordingRegion.Top,
            recordingRegion.Width,
            recordingRegion.Height);
    }

    private RecordingRegionContract? ResolveAppliedRecordingRegion(
        RecordingRegionContract? recordingRegion,
        RecordingCaptureIntentContract? recordingCaptureIntent)
    {
        if (recordingCaptureIntent is null)
            return null;

        recordingCaptureIntent.Validate();

        if (_screenCapture is null)
            throw new InvalidOperationException("Screen capture must be initialized before region capture can start.");

        SizeInt32 sourceSize = _screenCapture.SourceSize;
        if (recordingRegion is not null
            && recordingRegion.SourceWidth == sourceSize.Width
            && recordingRegion.SourceHeight == sourceSize.Height)
        {
            recordingRegion.Validate();
            return recordingCaptureIntent.ToRecordingRegionContract(
                recordingRegion.SourceDisplayName,
                sourceSize.Width,
                sourceSize.Height);
        }

        return recordingCaptureIntent.ToRecordingRegionContract(
            recordingRegion?.SourceDisplayName,
            sourceSize.Width,
            sourceSize.Height);
    }

    private IReadOnlyCollection<CursorSample> BuildPersistedCursorSamples()
    {
        if (!_selectedRegionAppliedToPrimaryMedia
            || _appliedRecordingRegion is null
            || _recordingCaptureIntent is null
            || _cursorTracker is null)
        {
            return _cursorTracker?.Samples ?? Array.Empty<CursorSample>();
        }

        int offsetX = _recordingCaptureIntent.TargetDisplayVirtualLeft + _appliedRecordingRegion.Left;
        int offsetY = _recordingCaptureIntent.TargetDisplayVirtualTop + _appliedRecordingRegion.Top;
        return _cursorTracker.Samples
            .Select(sample => new CursorSample(
                sample.X - offsetX,
                sample.Y - offsetY,
                sample.CursorType,
                sample.TimestampTicks))
            .ToArray();
    }

    private IReadOnlyCollection<ClickEvent> BuildPersistedClickEvents()
    {
        if (!_selectedRegionAppliedToPrimaryMedia
            || _appliedRecordingRegion is null
            || _recordingCaptureIntent is null
            || _clickTracker is null)
        {
            return _clickTracker?.Events ?? Array.Empty<ClickEvent>();
        }

        int offsetX = _recordingCaptureIntent.TargetDisplayVirtualLeft + _appliedRecordingRegion.Left;
        int offsetY = _recordingCaptureIntent.TargetDisplayVirtualTop + _appliedRecordingRegion.Top;
        return _clickTracker.Events
            .Select(clickEvent => new ClickEvent(
                clickEvent.X - offsetX,
                clickEvent.Y - offsetY,
                clickEvent.Button,
                clickEvent.IsDown,
                clickEvent.TimestampTicks))
            .ToArray();
    }

    public void Dispose()
    {
        _screenCapture?.Dispose();
        _cursorTracker?.Dispose();
        _clickTracker?.Dispose();
        _keyboardTracker?.Dispose();
        _webcam?.Dispose();
        _systemAudio?.Dispose();
        _micAudio?.Dispose();
        _encoder?.Dispose();
        _frameQueue?.Dispose();
    }
}
