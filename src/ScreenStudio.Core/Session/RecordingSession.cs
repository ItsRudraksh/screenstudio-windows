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
    private RecordingCaptureIntentContract? _recordingCaptureIntent;
    private RecordingRegionContract? _appliedRecordingRegion;
    private bool _selectedRegionAppliedToPrimaryMedia;
    private int _targetFps = 60;
    private int _bitrateBps = 20_000_000;
    private RecordingSpanPersistenceState? _activeSpan;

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

        _activeSpan = CreateSpanPersistenceState(
            ordinal: _recordedSpans.Count + 1,
            startOffsetMs: 0,
            durationMs: null,
            includeWebcam: _webcam is not null,
            includeSystemAudio: _systemAudioCaptured,
            includeMicAudio: _micAudioCaptured);
        _recordedSpans.Add(_activeSpan);
        PersistRecordingArtifacts(RecordingRuntimeDocument.PendingFinalizeState, durationMs: null);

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

            if (_activeSpan is not null)
            {
                _activeSpan = _activeSpan with { DurationMs = _clock.Elapsed.TotalMilliseconds };
                _recordedSpans[^1] = _activeSpan;
            }

            PersistRecordingArtifacts(
                RecordingRuntimeDocument.FinalizedFinalizeState,
                _clock.Elapsed.TotalMilliseconds);

            completedSuccessfully = true;
        }
        finally
        {
            IsRecording = false;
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
