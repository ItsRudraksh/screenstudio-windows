using ScreenStudio.Core.Compositing;
using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.PostProcessing;

namespace ScreenStudio.Core.Export;

public sealed record PreviewFrameResult(byte[] Pixels, int Width, int Height);

public static class PreviewFrameRenderer
{
    internal static void EnsurePreviewSupported(RecordingSessionData session)
    {
        ArgumentNullException.ThrowIfNull(session);
    }

    public static PreviewFrameResult Render(RecordingSessionData session, ExportSettings settings, double editedMs)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(settings);
        EnsurePreviewSupported(session);

        var meta = session.Metadata;
        var compiledTimeline = TimelineValidator.Compile(session.TimelineEdits);
        var mapper = new TimelineMapper(compiledTimeline);
        var webcamLayoutResolver = new WebcamLayoutTimelineResolver(session.WebcamLayout);
        var cursorVisibilityResolver = new CursorVisibilityTimelineResolver(session.CursorVisibility);
        double clampedEditedMs = Math.Min(Math.Max(0, editedMs), compiledTimeline.EditedDurationMs);
        double sourceSessionMs = mapper.MapEditedToSource(clampedEditedMs);

        var renderPlan = ExportRenderPlanResolver.Resolve(settings, meta.TargetFps, meta.Width, meta.Height);
        using var compositor = new FrameCompositor(meta.Width, meta.Height, settings, renderPlan.LayoutPlan);

        byte[] outputBuffer = new byte[compositor.CanvasWidth * compositor.CanvasHeight * 4];
        ReadOnlySpan<byte> screenFrame;
        if (session.UsesSegmentedPrimaryVideo)
        {
            using var segmentedScreenCursor = new SegmentedPrimaryVideoCursor(
                session,
                meta.Width,
                meta.Height,
                meta.TargetFps > 0 ? meta.TargetFps : 60);
            screenFrame = segmentedScreenCursor.GetFrame(sourceSessionMs).ToArray();
        }
        else
        {
            double screenDurationMs = FFmpegFrameReader.ProbeVideoDurationMs(session.ScreenVideoPath);
            double stretchFactor = screenDurationMs > 0 && meta.DurationMs > 0
                ? meta.DurationMs / screenDurationMs
                : 1.0;

            using var screenReader = new FFmpegFrameReader(session.ScreenVideoPath, meta.Width, meta.Height, meta.TargetFps > 0 ? meta.TargetFps : 60);
            var screenCursor = new SequentialFrameCursor(screenReader, meta.Width * meta.Height * 4);
            if (!screenCursor.HasFrame)
                throw new InvalidOperationException("screen.mp4 did not yield any frames for preview.");

            double screenDecodeMs = stretchFactor > 0 ? sourceSessionMs / stretchFactor : sourceSessionMs;
            screenCursor.AdvanceTo(screenDecodeMs);
            screenFrame = screenCursor.CurrentFrame.ToArray();
        }

        var smoother = new CursorSmoother(
            session.CursorEvents,
            settings.CursorSmoothingTension,
            settings.CursorSmoothingEnabled);
        var cursorPresentation = new CursorPresentationResolver(session.CursorEvents, smoother, settings, cursorVisibilityResolver);
        var zoomer = new ZoomKeyframeGenerator(
            session.ClickEvents,
            session.ManualZoom,
            settings,
            smoother,
            mapper,
            meta.Width,
            meta.Height);
        var cursorState = cursorPresentation.Resolve(sourceSessionMs, clampedEditedMs);
        var zoomState = zoomer.GetZoomState(clampedEditedMs);
        var webcamMode = webcamLayoutResolver.Resolve(clampedEditedMs);
        var activeClicks = GetActiveClickIndicators(session.ClickEvents, sourceSessionMs, settings);
        string? keyboardHud = GetActiveKeyboardHud(session.KeyboardEvents, sourceSessionMs, settings);

        ReadOnlySpan<byte> webcamFrame = ReadOnlySpan<byte>.Empty;
        FFmpegFrameReader? webcamReader = null;
        SegmentedWebcamCursor? segmentedWebcamCursor = null;
        if (settings.WebcamPipEnabled
            && session.UsesSegmentedPrimaryVideo
            && meta.WebcamCaptured)
        {
            int webcamWidth = meta.WebcamWidth > 0 ? meta.WebcamWidth : 640;
            int webcamHeight = meta.WebcamHeight > 0 ? meta.WebcamHeight : 480;
            int webcamFps = meta.WebcamFps > 0 ? meta.WebcamFps : 30;

            segmentedWebcamCursor = new SegmentedWebcamCursor(session.Spans, webcamWidth, webcamHeight, webcamFps);
            if (segmentedWebcamCursor.TryGetFrame(sourceSessionMs, out ReadOnlySpan<byte> segmentedFrame))
            {
                compositor.SetupWebcamRenderer(webcamWidth, webcamHeight);
                webcamFrame = segmentedFrame.ToArray();
            }
        }
        else if (settings.WebcamPipEnabled
            && session.Capabilities.SupportsContinuousWebcamVideo
            && session.WebcamVideoPath is not null
            && meta.WebcamCaptured)
        {
            int webcamWidth = meta.WebcamWidth > 0 ? meta.WebcamWidth : 640;
            int webcamHeight = meta.WebcamHeight > 0 ? meta.WebcamHeight : 480;
            int webcamFps = meta.WebcamFps > 0 ? meta.WebcamFps : 30;

            webcamReader = new FFmpegFrameReader(session.WebcamVideoPath, webcamWidth, webcamHeight, webcamFps);
            var webcamCursor = new SequentialFrameCursor(webcamReader, webcamWidth * webcamHeight * 4);
            if (webcamCursor.HasFrame)
            {
                compositor.SetupWebcamRenderer(webcamWidth, webcamHeight);
                double webcamOffsetMs = meta.WebcamStartOffsetTicks > 0 && meta.ClockFrequency > 0
                    ? meta.WebcamStartOffsetTicks / (meta.ClockFrequency / 1000.0)
                    : 0.0;
                webcamCursor.AdvanceTo(Math.Max(0, sourceSessionMs - webcamOffsetMs));
                webcamFrame = webcamCursor.CurrentFrame;
            }
        }

        try
        {
            compositor.ComposeFrame(
                screenFrame,
                cursorState,
                zoomState,
                activeClicks,
                keyboardHud,
                webcamFrame,
                webcamMode,
                outputBuffer);
        }
        finally
        {
            segmentedWebcamCursor?.Dispose();
            webcamReader?.Dispose();
        }

        return new PreviewFrameResult(outputBuffer, compositor.CanvasWidth, compositor.CanvasHeight);
    }

    internal static string? GetActiveKeyboardHud(
        KeyboardEventData[] events, double timestampMs, ExportSettings settings)
    {
        if (!settings.KeyboardHudEnabled || events.Length == 0)
            return null;

        KeyboardEventData? latestDown = null;
        for (int i = events.Length - 1; i >= 0; i--)
        {
            var ev = events[i];
            if (!ev.IsDown || ev.TimestampMs > timestampMs)
                continue;

            bool hasModifier = ev.Ctrl || ev.Shift || ev.Alt || ev.Win;
            bool isModifierKey = ev.VkCode is 0x10 or 0x11 or 0x12
                              or 0x5B or 0x5C
                              or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;
            if (isModifierKey && !hasModifier)
                continue;
            if (!isModifierKey && !hasModifier)
                continue;

            latestDown = ev;
            break;
        }

        if (latestDown is null)
            return null;

        var down = latestDown.Value;
        double? upTimestampMs = null;
        for (int i = 0; i < events.Length; i++)
        {
            var ev = events[i];
            if (ev.IsDown || ev.VkCode != down.VkCode || ev.TimestampMs < down.TimestampMs)
                continue;

            upTimestampMs = ev.TimestampMs;
            break;
        }

        if (upTimestampMs.HasValue && timestampMs > upTimestampMs.Value + settings.KeyboardHudDurationMs)
            return null;

        var parts = new List<string>(4);
        if (down.Ctrl) parts.Add("Ctrl");
        if (down.Shift) parts.Add("Shift");
        if (down.Alt) parts.Add("Alt");
        if (down.Win) parts.Add("Win");

        bool isModKey = down.VkCode is 0x10 or 0x11 or 0x12
                      or 0x5B or 0x5C
                      or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;
        if (!isModKey)
            parts.Add(down.KeyLabel);

        return string.Join(" + ", parts);
    }

    internal static ClickIndicatorState[] GetActiveClickIndicators(
        ClickEventData[] clicks, double timestampMs, ExportSettings settings)
    {
        if (!settings.ClickIndicatorEnabled || clicks.Length == 0)
            return Array.Empty<ClickIndicatorState>();

        var active = new List<ClickIndicatorState>();
        foreach (var click in clicks)
        {
            if (!click.IsDown)
                continue;

            double elapsed = timestampMs - click.TimestampMs;
            if (elapsed < 0 || elapsed > settings.ClickIndicatorDurationMs)
                continue;

            active.Add(new ClickIndicatorState(click.X, click.Y, (float)(elapsed / settings.ClickIndicatorDurationMs)));
        }

        return active.ToArray();
    }
}
