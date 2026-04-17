using ScreenStudio.Core.Compositing;
using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.PostProcessing;
using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Export;

/// <summary>
/// Stateful preview renderer for monotonically increasing edited timestamps.
/// Reuses decode and compositing resources across frames for in-app playback preview.
/// </summary>
public sealed class PreviewPlaybackSession : IDisposable
{
    private const double ResetToleranceMs = 0.01;

    internal static void EnsurePlaybackSupported(RecordingSessionData session)
    {
        ArgumentNullException.ThrowIfNull(session);
    }

    private readonly RecordingSessionData _session;
    private readonly ExportSettings _settings;
    private readonly SessionMetadata _metadata;
    private readonly TimelineMapper _timelineMapper;
    private readonly FrameCompositor _compositor;
    private readonly byte[] _outputBuffer;
    private readonly double _screenStretchFactor;
    private readonly FFmpegFrameReader _screenReader;
    private readonly SequentialFrameCursor _screenCursor;
    private readonly SegmentedPrimaryVideoCursor? _segmentedScreenCursor;
    private readonly CursorSmoother _smoother;
    private readonly CursorPresentationResolver _cursorPresentation;
    private readonly ZoomKeyframeGenerator _zoomer;
    private readonly WebcamLayoutTimelineResolver _webcamLayoutResolver;
    private readonly CursorVisibilityTimelineResolver _cursorVisibilityResolver;
    private readonly FFmpegFrameReader? _webcamReader;
    private readonly SequentialFrameCursor? _webcamCursor;
    private readonly SegmentedWebcamCursor? _segmentedWebcamCursor;
    private readonly double _webcamStartOffsetMs;

    public PreviewPlaybackSession(RecordingSessionData session, ExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(settings);
        EnsurePlaybackSupported(session);

        _session = session;
        _settings = settings.Clone();
        _metadata = session.Metadata;

        var compiledTimeline = TimelineValidator.Compile(session.TimelineEdits);
        _timelineMapper = new TimelineMapper(compiledTimeline);
        _webcamLayoutResolver = new WebcamLayoutTimelineResolver(session.WebcamLayout);
        _cursorVisibilityResolver = new CursorVisibilityTimelineResolver(session.CursorVisibility);

        var renderPlan = ExportRenderPlanResolver.Resolve(
            _settings,
            _metadata.TargetFps,
            _metadata.Width,
            _metadata.Height);

        _compositor = new FrameCompositor(
            _metadata.Width,
            _metadata.Height,
            _settings,
            renderPlan.LayoutPlan);
        _outputBuffer = new byte[_compositor.CanvasWidth * _compositor.CanvasHeight * 4];

        if (session.UsesSegmentedPrimaryVideo)
        {
            _screenStretchFactor = 1.0;
            _screenReader = null!;
            _screenCursor = null!;
            _segmentedScreenCursor = new SegmentedPrimaryVideoCursor(
                session,
                _metadata.Width,
                _metadata.Height,
                _metadata.TargetFps > 0 ? _metadata.TargetFps : 60);
        }
        else
        {
            double actualVideoDurationMs = FFmpegFrameReader.ProbeVideoDurationMs(session.ScreenVideoPath);
            _screenStretchFactor = actualVideoDurationMs > 0 && _metadata.DurationMs > 0
                ? _metadata.DurationMs / actualVideoDurationMs
                : 1.0;

            _screenReader = new FFmpegFrameReader(
                session.ScreenVideoPath,
                _metadata.Width,
                _metadata.Height,
                _metadata.TargetFps > 0 ? _metadata.TargetFps : 60);
            _screenCursor = new SequentialFrameCursor(_screenReader, _metadata.Width * _metadata.Height * 4);
            if (!_screenCursor.HasFrame)
                throw new InvalidOperationException("screen.mp4 did not yield any frames for preview playback.");
            _segmentedScreenCursor = null;
        }

        _smoother = new CursorSmoother(session.CursorEvents, _settings.CursorSmoothingTension);
        _cursorPresentation = new CursorPresentationResolver(session.CursorEvents, _smoother, _settings, _cursorVisibilityResolver);
        _zoomer = new ZoomKeyframeGenerator(
            session.ClickEvents,
            session.ManualZoom,
            _settings,
            _smoother,
            _timelineMapper,
            _metadata.Width,
            _metadata.Height);

        if (_settings.WebcamPipEnabled
            && session.UsesSegmentedPrimaryVideo
            && _metadata.WebcamCaptured)
        {
            int webcamWidth = _metadata.WebcamWidth > 0 ? _metadata.WebcamWidth : 640;
            int webcamHeight = _metadata.WebcamHeight > 0 ? _metadata.WebcamHeight : 480;
            int webcamFps = _metadata.WebcamFps > 0 ? _metadata.WebcamFps : 30;
            _segmentedWebcamCursor = new SegmentedWebcamCursor(session.Spans, webcamWidth, webcamHeight, webcamFps);
            _webcamReader = null;
            _webcamCursor = null;
            _webcamStartOffsetMs = 0.0;
            _compositor.SetupWebcamRenderer(webcamWidth, webcamHeight);
        }
        else if (_settings.WebcamPipEnabled
            && session.Capabilities.SupportsContinuousWebcamVideo
            && session.WebcamVideoPath is not null
            && _metadata.WebcamCaptured)
        {
            int webcamWidth = _metadata.WebcamWidth > 0 ? _metadata.WebcamWidth : 640;
            int webcamHeight = _metadata.WebcamHeight > 0 ? _metadata.WebcamHeight : 480;
            int webcamFps = _metadata.WebcamFps > 0 ? _metadata.WebcamFps : 30;

            _webcamStartOffsetMs = _metadata.WebcamStartOffsetTicks > 0 && _metadata.ClockFrequency > 0
                ? _metadata.WebcamStartOffsetTicks / (_metadata.ClockFrequency / 1000.0)
                : 0.0;

            _webcamReader = new FFmpegFrameReader(session.WebcamVideoPath, webcamWidth, webcamHeight, webcamFps);
            _webcamCursor = new SequentialFrameCursor(_webcamReader, webcamWidth * webcamHeight * 4);
            if (!_webcamCursor.HasFrame)
            {
                _webcamReader.Dispose();
                _webcamReader = null;
                _webcamCursor = null;
            }
            else
            {
                _compositor.SetupWebcamRenderer(webcamWidth, webcamHeight);
            }
        }
        else
        {
            _segmentedWebcamCursor = null;
            _webcamReader = null;
            _webcamCursor = null;
            _webcamStartOffsetMs = 0.0;
        }
    }

    public double EditedDurationMs => _timelineMapper.EditedDurationMs;

    public double? LastRenderedEditedMs { get; private set; }

    internal static double ClampEditedMs(double editedMs, double editedDurationMs)
        => Math.Min(Math.Max(0, editedMs), editedDurationMs);

    internal static bool RequiresResetForEditedTime(double? lastRenderedEditedMs, double requestedEditedMs)
        => lastRenderedEditedMs.HasValue
        && requestedEditedMs + ResetToleranceMs < lastRenderedEditedMs.Value;

    public PreviewFrameResult Render(double editedMs)
    {
        double clampedEditedMs = ClampEditedMs(editedMs, EditedDurationMs);
        if (RequiresResetForEditedTime(LastRenderedEditedMs, clampedEditedMs))
        {
            throw new InvalidOperationException(
                "Preview playback session only supports monotonically increasing edited timestamps. " +
                "Recreate the session before seeking backwards.");
        }

        double sourceSessionMs = _timelineMapper.MapEditedToSource(clampedEditedMs);
        ReadOnlySpan<byte> screenFrame;
        if (_segmentedScreenCursor is not null)
        {
            screenFrame = _segmentedScreenCursor.GetFrame(sourceSessionMs);
        }
        else
        {
            double screenDecodeMs = _screenStretchFactor > 0
                ? sourceSessionMs / _screenStretchFactor
                : sourceSessionMs;
            _screenCursor.AdvanceTo(screenDecodeMs);
            screenFrame = _screenCursor.CurrentFrame;
        }

        ReadOnlySpan<byte> webcamFrame = ReadOnlySpan<byte>.Empty;
        if (_segmentedWebcamCursor is not null)
        {
            _segmentedWebcamCursor.TryGetFrame(sourceSessionMs, out webcamFrame);
        }
        else if (_webcamCursor is not null)
        {
            _webcamCursor.AdvanceTo(Math.Max(0, sourceSessionMs - _webcamStartOffsetMs));
            webcamFrame = _webcamCursor.CurrentFrame;
        }

        var cursorState = _cursorPresentation.Resolve(sourceSessionMs, clampedEditedMs);
        var zoomState = _zoomer.GetZoomState(clampedEditedMs);
        var webcamMode = _webcamLayoutResolver.Resolve(clampedEditedMs);
        var activeClicks = PreviewFrameRenderer.GetActiveClickIndicators(
            _session.ClickEvents,
            sourceSessionMs,
            _settings);
        string? keyboardHud = PreviewFrameRenderer.GetActiveKeyboardHud(
            _session.KeyboardEvents,
            sourceSessionMs,
            _settings);

        _compositor.ComposeFrame(
            screenFrame,
            cursorState,
            zoomState,
            activeClicks,
            keyboardHud,
            webcamFrame,
            webcamMode,
            _outputBuffer);

        LastRenderedEditedMs = clampedEditedMs;
        return new PreviewFrameResult(_outputBuffer, _compositor.CanvasWidth, _compositor.CanvasHeight);
    }

    public void Dispose()
    {
        _segmentedWebcamCursor?.Dispose();
        _segmentedScreenCursor?.Dispose();
        _webcamReader?.Dispose();
        if (_segmentedScreenCursor is null)
            _screenReader.Dispose();
        _compositor.Dispose();
    }
}
