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
    private const string ScreenSourceId = "screen-recording";
    private const string WebcamSourceId = "webcam-recording";
    private const string SystemAudioSourceId = "system-audio-recording";
    private const string MicAudioSourceId = "microphone-audio-recording";

    // Shared clock — started once, read by all threads
    private readonly HighResolutionClock _clock = new();
    private readonly RecordingLifecycleMarkerStore _lifecycleMarkerStore = new();
    private readonly List<RecordingSpanPersistenceState> _recordedSpans = [];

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
    private bool _anySystemAudioCaptured;
    private bool _anyMicAudioCaptured;
    private bool _anyWebcamCaptured;
    private int _recordedFrameCount;
    private int _recordedDroppedFrames;
    private GraphicsCaptureItem? _captureItem;
    private string? _webcamDeviceId;
    private RecordingCaptureIntentContract? _recordingCaptureIntent;
    private RecordingRegionContract? _appliedRecordingRegion;
    private bool _selectedRegionAppliedToPrimaryMedia;
    private int _targetFps = 60;
    private int _bitrateBps = 20_000_000;
    private RecordingSpanPersistenceState? _activeSpan;
    private bool _isPaused;

    public bool IsRecording { get; private set; }
    public bool IsPaused => _isPaused;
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
        _captureItem = captureItem;
        _webcamDeviceId = webcamDeviceId;

        // Create timestamped session output folder
        _outputDir = SessionStoragePaths.CreateTimestampedSessionDirectoryPath(outputBaseDir, DateTime.Now);
        Directory.CreateDirectory(_outputDir);

        _targetFps = targetFps;
        _bitrateBps = bitrateMbps * 1_000_000;

        // Cursor tracking
        _cursorTracker = new CursorTracker(_clock);
        _clickTracker  = new ClickTracker(_clock);
        _keyboardTracker = new KeyboardTracker(_clock);
        InitializePreviewCapture();
        await Task.CompletedTask;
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
        if (IsRecording || _isPaused) return;

        _recordingCaptureIntent = recordingCaptureIntent?.Clone();
        _appliedRecordingRegion = ResolveAppliedRecordingRegion(recordingRegion, _recordingCaptureIntent);
        _selectedRegionAppliedToPrimaryMedia = _recordingCaptureIntent is not null && _appliedRecordingRegion is not null;
        _startTime = DateTime.UtcNow;
        _anySystemAudioCaptured = false;
        _anyMicAudioCaptured = false;
        _anyWebcamCaptured = false;
        _recordedFrameCount = 0;
        _recordedDroppedFrames = 0;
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

        await StartNewActiveSpanAsync();
        PersistRecordingArtifacts(RecordingRuntimeDocument.PendingFinalizeState, durationMs: null);

        IsRecording = true;
        _isPaused = false;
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
        if (!IsRecording && !_isPaused) return;

        bool completedSuccessfully = false;

        _lifecycleMarkerStore.Save(_outputDir, new RecordingLifecycleMarker
        {
            State = RecordingLifecycleState.Finalizing,
            UpdatedUtc = DateTime.UtcNow,
            RecordingStartTimeUtc = _startTime,
        });

        try
        {
            if (IsRecording)
                await FinalizeActiveSpanAsync();

            // Write all metadata/event JSON files
            var writer = new SessionOutputWriter();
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

            SizeInt32 captureSize = _screenCapture?.CaptureSize ?? _captureItem!.Size;

            writer.WriteSessionMetadata(
                Path.Combine(_outputDir, SessionStoragePaths.SessionMetadataFileName),
                new SessionMetadata
                {
                    Width                        = captureSize.Width,
                    Height                       = captureSize.Height,
                    TargetFps                    = _targetFps,
                    TotalFrames                  = _recordedFrameCount,
                    DroppedFrames                = _recordedDroppedFrames,
                    DurationMs                   = _clock.Elapsed.TotalMilliseconds,
                    StartTimeUtc                 = _startTime,
                    SystemAudioStartOffsetTicks  = 0,
                    MicAudioStartOffsetTicks     = 0,
                    ClockFrequency               = HighResolutionClock.Frequency,
                    SystemAudioCaptured          = _anySystemAudioCaptured,
                    MicAudioCaptured             = _anyMicAudioCaptured,
                    KeyboardEventsCaptured       = true,
                    KeyboardTypingTelemetryCaptured = true,
                    WebcamCaptured               = _anyWebcamCaptured,
                    WebcamWidth                  = _webcam?.Width  ?? 0,
                    WebcamHeight                 = _webcam?.Height ?? 0,
                    WebcamFps                    = _anyWebcamCaptured ? 30 : 0,
                    WebcamStartOffsetTicks       = 0,
                });

            PersistRecordingArtifacts(
                RecordingRuntimeDocument.FinalizedFinalizeState,
                _clock.Elapsed.TotalMilliseconds);

            completedSuccessfully = true;
        }
        finally
        {
            IsRecording = false;
            _isPaused = false;
            _recordingCaptureIntent = null;
            _appliedRecordingRegion = null;
            _selectedRegionAppliedToPrimaryMedia = false;
            _activeSpan = null;
            _recordedSpans.Clear();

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

    public async Task PauseRecordingAsync()
    {
        if (!IsRecording || _isPaused)
            return;

        await FinalizeActiveSpanAsync();
        IsRecording = false;
        _isPaused = true;
        PersistRecordingArtifacts(RecordingRuntimeDocument.PendingFinalizeState, durationMs: null);
        _lifecycleMarkerStore.Save(_outputDir, new RecordingLifecycleMarker
        {
            State = RecordingLifecycleState.Paused,
            UpdatedUtc = DateTime.UtcNow,
            RecordingStartTimeUtc = _startTime,
        });
    }

    public async Task ResumeRecordingAsync()
    {
        if (!_isPaused)
            return;

        _lifecycleMarkerStore.Save(_outputDir, new RecordingLifecycleMarker
        {
            State = RecordingLifecycleState.Resuming,
            UpdatedUtc = DateTime.UtcNow,
            RecordingStartTimeUtc = _startTime,
        });

        await StartNewActiveSpanAsync();
        _isPaused = false;
        IsRecording = true;
        PersistRecordingArtifacts(RecordingRuntimeDocument.PendingFinalizeState, durationMs: null);
        _lifecycleMarkerStore.Save(_outputDir, new RecordingLifecycleMarker
        {
            State = RecordingLifecycleState.Recording,
            UpdatedUtc = DateTime.UtcNow,
            RecordingStartTimeUtc = _startTime,
        });
    }

    internal static RecordingPersistenceArtifacts BuildPersistenceArtifacts(
        IReadOnlyList<RecordingSpanPersistenceState> spans,
        string finalizeState,
        double? durationMs,
        RecordingCaptureIntentContract? recordingCaptureIntent,
        bool selectedRegionAppliedToPrimaryMedia)
    {
        ArgumentNullException.ThrowIfNull(spans);

        if (spans.Count == 0)
            throw new InvalidOperationException("At least one recording span is required.");

        var groupedSources = spans
            .SelectMany(CreateSourceEntries)
            .GroupBy(entry => entry.SourceId, StringComparer.OrdinalIgnoreCase)
            .Select(group => new SessionMediaSource
            {
                Id = group.Key,
                Role = group.First().Role,
                Origin = SessionMediaSourceResolver.RecordedOrigin,
                Segments = group
                    .OrderBy(entry => entry.StartOffsetMs)
                    .Select(entry => new SessionMediaSegment
                    {
                        Id = entry.SegmentId,
                        RelativePath = entry.RelativePath,
                        StartMs = entry.StartOffsetMs,
                        DurationMs = entry.DurationMs,
                    })
                    .ToArray(),
            })
            .OrderBy(source => source.Role, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var mediaSources = new SessionMediaSourcesDocument
        {
            Sources = groupedSources,
        };

        var runtime = new RecordingRuntimeDocument
        {
            TimelineModel = spans.Count > 1
                ? RecordingRuntimeDocument.SegmentedSpansTimelineModel
                : RecordingRuntimeDocument.SingleSpanTimelineModel,
            CaptureMode = selectedRegionAppliedToPrimaryMedia
                ? RecordingRuntimeDocument.RegionCaptureMode
                : RecordingRuntimeDocument.DisplayCaptureMode,
            RequestedCaptureMode = recordingCaptureIntent is null ? null : RecordingRuntimeDocument.RegionCaptureMode,
            SelectedRegionAppliedToPrimaryMedia = recordingCaptureIntent is null ? null : selectedRegionAppliedToPrimaryMedia,
            FinalizeState = finalizeState,
            Spans = spans
                .OrderBy(span => span.StartOffsetMs)
                .Select(span => new RecordingRuntimeSpanDocument
                {
                    Id = span.Id,
                    StartOffsetMs = span.StartOffsetMs,
                    DurationMs = span.DurationMs,
                    PrimaryVideoSourceId = ScreenSourceId,
                    PrimaryVideoSegmentId = span.ScreenSegmentId,
                    WebcamVideoSourceId = span.WebcamSegmentId is null ? null : WebcamSourceId,
                    WebcamVideoSegmentId = span.WebcamSegmentId,
                    WebcamStartOffsetMs = span.WebcamSegmentId is null ? null : 0,
                    SystemAudioSourceId = span.SystemAudioSegmentId is null ? null : SystemAudioSourceId,
                    SystemAudioSegmentId = span.SystemAudioSegmentId,
                    SystemAudioStartOffsetMs = span.SystemAudioSegmentId is null ? null : 0,
                    MicrophoneAudioSourceId = span.MicAudioSegmentId is null ? null : MicAudioSourceId,
                    MicrophoneAudioSegmentId = span.MicAudioSegmentId,
                    MicrophoneAudioStartOffsetMs = span.MicAudioSegmentId is null ? null : 0,
                })
                .ToArray(),
        };

        return new RecordingPersistenceArtifacts
        {
            MediaSources = mediaSources,
            Capabilities = SessionMediaSourceResolver.CreateCapabilityDocument(mediaSources),
            Runtime = runtime,
            DurationMs = durationMs,
        };
    }

    private async Task StartNewActiveSpanAsync()
    {
        int ordinal = _recordedSpans.Count + 1;
        double startOffsetMs = _clock.Elapsed.TotalMilliseconds;

        DisposeActiveCaptureResources();

        _frameQueue = new BlockingCollection<FrameData>(boundedCapacity: 120);
        _encoder = new FFmpegEncoder();
        _screenCapture = CreateScreenCaptureEngine(_frameQueue);
        ConfigurePrimaryCaptureForRecording(_appliedRecordingRegion);

        _activeSpan = CreateSpanPersistenceState(
            ordinal,
            startOffsetMs,
            durationMs: null,
            includeWebcam: !string.IsNullOrWhiteSpace(_webcamDeviceId),
            includeSystemAudio: true,
            includeMicAudio: true);
        _recordedSpans.Add(_activeSpan);

        EnsureParentDirectoryExists(Path.Combine(_outputDir, _activeSpan.ScreenRelativePath));
        _systemAudio = new SystemAudioCapture(_clock);
        _micAudio = new MicrophoneCapture(_clock);
        string? systemAudioPath = _activeSpan.SystemAudioRelativePath is null
            ? null
            : Path.Combine(_outputDir, _activeSpan.SystemAudioRelativePath);
        string? micAudioPath = _activeSpan.MicAudioRelativePath is null
            ? null
            : Path.Combine(_outputDir, _activeSpan.MicAudioRelativePath);

        if (systemAudioPath is not null)
        {
            EnsureParentDirectoryExists(systemAudioPath);
            _systemAudioCaptured = _systemAudio.Start(systemAudioPath);
            if (!_systemAudioCaptured)
            {
                _activeSpan = _activeSpan with
                {
                    SystemAudioSegmentId = null,
                    SystemAudioRelativePath = null,
                };
                _recordedSpans[^1] = _activeSpan;
            }
        }

        if (micAudioPath is not null)
        {
            EnsureParentDirectoryExists(micAudioPath);
            _micAudioCaptured = _micAudio.Start(micAudioPath);
            if (!_micAudioCaptured)
            {
                _activeSpan = _activeSpan with
                {
                    MicAudioSegmentId = null,
                    MicAudioRelativePath = null,
                };
                _recordedSpans[^1] = _activeSpan;
            }
        }

        _anySystemAudioCaptured |= _systemAudioCaptured;
        _anyMicAudioCaptured |= _micAudioCaptured;

        if (!string.IsNullOrWhiteSpace(_webcamDeviceId))
        {
            try
            {
                _webcam = new WebcamCapture(_clock);
                string webcamPath = Path.Combine(_outputDir, _activeSpan.WebcamRelativePath ?? SessionStoragePaths.WebcamVideoFileName);
                EnsureParentDirectoryExists(webcamPath);
                await _webcam.InitializeAsync(
                    _webcamDeviceId,
                    webcamPath,
                    targetFps: 30,
                    bitrateBps: 3_000_000);
                await _webcam.StartCapturingAsync();
                _anyWebcamCaptured = true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[RecordingSession] Webcam span start failed: {ex.Message}");
                _webcam?.Dispose();
                _webcam = null;
                _activeSpan = _activeSpan with
                {
                    WebcamSegmentId = null,
                    WebcamRelativePath = null,
                };
                _recordedSpans[^1] = _activeSpan;
            }
        }
        else
        {
            _webcam = null;
        }

        if (!_clock.ElapsedTicks.Equals(0) || _recordedSpans.Count > 1)
            _clock.Start();
        else
            _clock.Start();

        _encoder.Initialize(
            outputPath: Path.Combine(_outputDir, _activeSpan.ScreenRelativePath),
            width: _screenCapture.CaptureSize.Width,
            height: _screenCapture.CaptureSize.Height,
            fps: _targetFps,
            bitrateBps: _bitrateBps);

        _encoderTask = Task.Run(() =>
        {
            foreach (var frame in _frameQueue.GetConsumingEnumerable())
                _encoder.WriteFrame(frame);
        });

        _screenCapture.StartCapture();
        _cursorTracker!.Start();
        _clickTracker!.Start();
        _keyboardTracker!.Start();
    }

    private async Task FinalizeActiveSpanAsync()
    {
        if (_activeSpan is null)
            return;

        _screenCapture?.StopCapture();
        _cursorTracker?.Stop();
        _clickTracker?.Stop();
        _keyboardTracker?.Stop();
        if (_webcam is not null)
            await _webcam.StopAsync();
        _systemAudio?.Stop();
        _micAudio?.Stop();

        _frameQueue?.CompleteAdding();
        if (_encoderTask is not null)
            await _encoderTask;

        _encoder?.FinalizeFile();
        _recordedFrameCount += _screenCapture?.FrameCount ?? 0;
        _recordedDroppedFrames += _screenCapture?.DroppedFrames ?? 0;
        _clock.Stop();

        _activeSpan = _activeSpan with
        {
            DurationMs = Math.Max(0, _clock.Elapsed.TotalMilliseconds - _activeSpan.StartOffsetMs),
        };
        _recordedSpans[^1] = _activeSpan;

        InitializePreviewCapture();
    }

    private RecordingSpanPersistenceState CreateSpanPersistenceState(
        int ordinal,
        double startOffsetMs,
        double? durationMs,
        bool includeWebcam,
        bool includeSystemAudio,
        bool includeMicAudio)
    {
        string spanId = ordinal == 1
            ? SingleSpanRuntimeId
            : $"span-{ordinal:000}";

        string screenSegmentId = $"{ScreenSourceId}-segment-{ordinal:000}";
        string? webcamSegmentId = includeWebcam ? $"{WebcamSourceId}-segment-{ordinal:000}" : null;
        string? systemAudioSegmentId = includeSystemAudio ? $"{SystemAudioSourceId}-segment-{ordinal:000}" : null;
        string? micAudioSegmentId = includeMicAudio ? $"{MicAudioSourceId}-segment-{ordinal:000}" : null;

        return new RecordingSpanPersistenceState
        {
            Id = spanId,
            StartOffsetMs = startOffsetMs,
            DurationMs = durationMs,
            ScreenSegmentId = screenSegmentId,
            ScreenRelativePath = ResolveRecordedRelativePath(SessionMediaSourceResolver.ScreenRole, screenSegmentId, ordinal, SessionStoragePaths.ScreenVideoFileName),
            WebcamSegmentId = webcamSegmentId,
            WebcamRelativePath = webcamSegmentId is null
                ? null
                : ResolveRecordedRelativePath(SessionMediaSourceResolver.WebcamRole, webcamSegmentId, ordinal, SessionStoragePaths.WebcamVideoFileName),
            SystemAudioSegmentId = systemAudioSegmentId,
            SystemAudioRelativePath = systemAudioSegmentId is null
                ? null
                : ResolveRecordedRelativePath(SessionMediaSourceResolver.SystemAudioRole, systemAudioSegmentId, ordinal, SessionStoragePaths.SystemAudioFileName),
            MicAudioSegmentId = micAudioSegmentId,
            MicAudioRelativePath = micAudioSegmentId is null
                ? null
                : ResolveRecordedRelativePath(SessionMediaSourceResolver.MicrophoneAudioRole, micAudioSegmentId, ordinal, SessionStoragePaths.MicAudioFileName),
        };
    }

    private void PersistRecordingArtifacts(string finalizeState, double? durationMs)
    {
        var artifacts = BuildPersistenceArtifacts(
            _recordedSpans,
            finalizeState,
            durationMs,
            _recordingCaptureIntent,
            _selectedRegionAppliedToPrimaryMedia);
        var writer = new SessionOutputWriter();
        writer.WriteMediaSources(
            Path.Combine(_outputDir, SessionStoragePaths.MediaSourcesFileName),
            artifacts.MediaSources);
        writer.WriteSessionCapabilities(
            Path.Combine(_outputDir, SessionStoragePaths.SessionCapabilitiesFileName),
            artifacts.Capabilities);
        writer.WriteRecordingRuntime(
            Path.Combine(_outputDir, SessionStoragePaths.RecordingRuntimeFileName),
            artifacts.Runtime);
    }

    private static IEnumerable<RecordingSourceEntry> CreateSourceEntries(RecordingSpanPersistenceState span)
    {
        yield return new RecordingSourceEntry(
            ScreenSourceId,
            SessionMediaSourceResolver.ScreenRole,
            span.ScreenSegmentId,
            span.ScreenRelativePath,
            span.StartOffsetMs,
            span.DurationMs);

        if (span.WebcamSegmentId is not null && span.WebcamRelativePath is not null)
        {
            yield return new RecordingSourceEntry(
                WebcamSourceId,
                SessionMediaSourceResolver.WebcamRole,
                span.WebcamSegmentId,
                span.WebcamRelativePath,
                span.StartOffsetMs,
                span.DurationMs);
        }

        if (span.SystemAudioSegmentId is not null && span.SystemAudioRelativePath is not null)
        {
            yield return new RecordingSourceEntry(
                SystemAudioSourceId,
                SessionMediaSourceResolver.SystemAudioRole,
                span.SystemAudioSegmentId,
                span.SystemAudioRelativePath,
                span.StartOffsetMs,
                span.DurationMs);
        }

        if (span.MicAudioSegmentId is not null && span.MicAudioRelativePath is not null)
        {
            yield return new RecordingSourceEntry(
                MicAudioSourceId,
                SessionMediaSourceResolver.MicrophoneAudioRole,
                span.MicAudioSegmentId,
                span.MicAudioRelativePath,
                span.StartOffsetMs,
                span.DurationMs);
        }
    }

    private static string ResolveRecordedRelativePath(string role, string segmentId, int ordinal, string legacyFileName)
    {
        if (ordinal == 1)
            return legacyFileName;

        string extension = Path.GetExtension(legacyFileName);
        return SessionStoragePaths.GetRecordedSegmentRelativePath(role, segmentId, extension);
    }

    private static void EnsureParentDirectoryExists(string path)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);
    }

    private void InitializePreviewCapture()
    {
        if (_captureItem is null)
            throw new InvalidOperationException("Capture item is not initialized.");

        DisposeScreenCaptureOnly();
        _frameQueue = new BlockingCollection<FrameData>(boundedCapacity: 120);
        _screenCapture = CreateScreenCaptureEngine(_frameQueue);
        ConfigurePrimaryCaptureForRecording(_appliedRecordingRegion);
        _screenCapture.StartPreview();
    }

    private ScreenCaptureEngine CreateScreenCaptureEngine(BlockingCollection<FrameData> frameQueue)
    {
        if (_captureItem is null)
            throw new InvalidOperationException("Capture item is not initialized.");

        var screenCapture = new ScreenCaptureEngine(_clock, frameQueue, _targetFps);
        screenCapture.Initialize(_captureItem);
        screenCapture.PreviewFrameReady += (p, w, h) => PreviewFrameReady?.Invoke(p, w, h);
        return screenCapture;
    }

    private void DisposeActiveCaptureResources()
    {
        DisposeScreenCaptureOnly();
        _webcam?.Dispose();
        _webcam = null;
        _systemAudio?.Dispose();
        _systemAudio = null;
        _micAudio?.Dispose();
        _micAudio = null;
        _encoder?.Dispose();
        _encoder = null;
        _frameQueue?.Dispose();
        _frameQueue = null;
        _encoderTask = null;
    }

    private void DisposeScreenCaptureOnly()
    {
        _screenCapture?.Dispose();
        _screenCapture = null;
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
        DisposeActiveCaptureResources();
        _cursorTracker?.Dispose();
        _clickTracker?.Dispose();
        _keyboardTracker?.Dispose();
    }

    internal sealed record RecordingPersistenceArtifacts
    {
        public required SessionMediaSourcesDocument MediaSources { get; init; }

        public required SessionCapabilitiesDocument Capabilities { get; init; }

        public required RecordingRuntimeDocument Runtime { get; init; }

        public double? DurationMs { get; init; }
    }

    internal sealed record RecordingSpanPersistenceState
    {
        public required string Id { get; init; }

        public required double StartOffsetMs { get; init; }

        public required double? DurationMs { get; init; }

        public required string ScreenSegmentId { get; init; }

        public required string ScreenRelativePath { get; init; }

        public string? WebcamSegmentId { get; init; }

        public string? WebcamRelativePath { get; init; }

        public string? SystemAudioSegmentId { get; init; }

        public string? SystemAudioRelativePath { get; init; }

        public string? MicAudioSegmentId { get; init; }

        public string? MicAudioRelativePath { get; init; }
    }

    private sealed record RecordingSourceEntry(
        string SourceId,
        string Role,
        string SegmentId,
        string RelativePath,
        double StartOffsetMs,
        double? DurationMs);
}
