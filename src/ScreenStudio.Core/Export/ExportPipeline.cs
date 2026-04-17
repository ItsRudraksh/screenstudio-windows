using System.Diagnostics;
using System.Text;
using ScreenStudio.Core.Capture;
using ScreenStudio.Core.Compositing;
using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Encoding;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.PostProcessing;

namespace ScreenStudio.Core.Export;

/// <summary>
/// Top-level orchestrator for the post-processing export pipeline.
/// Reads → Composites → Encodes → Muxes audio → Produces final MP4 or GIF.
/// </summary>
public sealed class ExportPipeline
{
    private readonly Func<FFmpegVideoEncoderSettings, IExportVideoEncoder> _encoderFactory;

    internal static void EnsureExportSupported(RecordingSessionData session)
    {
        ArgumentNullException.ThrowIfNull(session);
    }

    public ExportPipeline()
        : this(CreateExportEncoder)
    {
    }

    internal ExportPipeline(Func<FFmpegVideoEncoderSettings, IExportVideoEncoder> encoderFactory)
    {
        _encoderFactory = encoderFactory ?? throw new ArgumentNullException(nameof(encoderFactory));
    }

    internal static string ResolveFfmpegPath() => Path.Combine(
        AppContext.BaseDirectory, "Assets", "ffmpeg", "ffmpeg.exe");

    internal static async Task<ExportExecutionPlan> PrepareExecutionPlanAsync(
        ExportSettings settings,
        int sourceFps,
        int sourceWidth,
        int sourceHeight,
        HardwareEncoderCapabilityDetector? detector = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var renderPlan = ExportRenderPlanResolver.Resolve(settings, sourceFps, sourceWidth, sourceHeight);
        detector ??= new HardwareEncoderCapabilityDetector();

        var capabilitySnapshot = await detector.DetectAsync(ct);
        var encoderPlan = new ExportEncoderPlan(
            capabilitySnapshot.SelectedEncoderKind,
            capabilitySnapshot.HardwareAvailable,
            capabilitySnapshot);

        return new ExportExecutionPlan(renderPlan, encoderPlan);
    }

    /// <summary>
    /// Runs the full export pipeline:
    ///   1. Load session data
    ///   2. Build CursorSmoother + ZoomKeyframeGenerator
    ///   3. Decode source frames
    ///   4. Composite each frame
    ///   5. Encode composited frames
    ///   6. Mix audio + mux final output
    ///   7. Cleanup temp files
    /// </summary>
    public async Task ExportAsync(
        string sessionDir,
        string outputPath,
        ExportSettings settings,
        IProgress<double>? progress = null,
        IProgress<ExportStatusUpdate>? statusProgress = null,
        CancellationToken ct = default)
    {
        // 1. Load session
        var session = SessionLoader.Load(sessionDir);
        EnsureExportSupported(session);
        var meta = session.Metadata;
        var compiledTimeline = TimelineValidator.Compile(session.TimelineEdits);
        var timelineMapper = new TimelineMapper(compiledTimeline);

        // 2. Build post-processors
        var smoother = new CursorSmoother(
            session.CursorEvents,
            settings.CursorSmoothingTension,
            settings.CursorSmoothingEnabled);
        var cursorVisibilityResolver = new CursorVisibilityTimelineResolver(session.CursorVisibility);
        var cursorPresentation = new CursorPresentationResolver(session.CursorEvents, smoother, settings, cursorVisibilityResolver);
        var zoomer = new ZoomKeyframeGenerator(
            session.ClickEvents,
            session.ManualZoom,
            settings,
            smoother,
            timelineMapper,
            meta.Width,
            meta.Height);

        // 3. Resolve the export render plan and the per-run encoder capability snapshot
        var executionPlan = await PrepareExecutionPlanAsync(
            settings,
            meta.TargetFps,
            meta.Width,
            meta.Height,
            ct: ct);
        var renderPlan = executionPlan.RenderPlan;
        var encoderPlan = executionPlan.EncoderPlan;

        Debug.WriteLine(
            $"[ExportPipeline] Encoder preflight selected {encoderPlan.SelectedEncoderKind} " +
            $"(hardwareAvailable={encoderPlan.HardwareAvailable}).");
        foreach (var probe in encoderPlan.CapabilitySnapshot.ProbeResults)
        {
            Debug.WriteLine(
                $"[ExportPipeline] Probe {probe.EncoderName}: listed={probe.Listed} " +
                $"attempted={probe.ProbeAttempted} succeeded={probe.ProbeSucceeded} " +
                $"exitCode={probe.ExitCode} reason={probe.FailureReason ?? "<none>"}");
        }

        int fps = renderPlan.RenderFps;
        int expectedFrames = (int)Math.Ceiling(timelineMapper.EditedDurationMs / 1000.0 * fps);
        if (expectedFrames <= 0) expectedFrames = 1;

        // 6. Intermediate composited-video path (no audio)
        string tempVideoPath = Path.Combine(sessionDir, "_composited_temp.mp4");

        var encodingOutcome = await ExecuteEncodeWithFallbackAsync(
            encoderPlan,
            tempVideoPath,
            statusProgress,
            (encoderSettings, attemptOutputPath, attemptCt) => EncodeVideoAttemptAsync(
                session,
                settings,
                renderPlan,
                timelineMapper,
                cursorPresentation,
                zoomer,
                session.WebcamLayout,
                fps,
                expectedFrames,
                attemptOutputPath,
                encoderSettings,
                progress,
                attemptCt),
            ct);

        ct.ThrowIfCancellationRequested();
        progress?.Report(0.88);
        statusProgress?.Report(new(
            $"Finalizing export with {encodingOutcome.EncoderSettings.StatusLabel}.",
            encodingOutcome.EncoderSettings.StatusLabel));

        // 9. Mux audio + composited video → final output
        if (renderPlan.IsGif)
        {
            await ExportGifAsync(tempVideoPath, outputPath, settings.Gif, ct);
        }
        else
        {
            await MuxAudioVideoAsync(tempVideoPath, session, outputPath, compiledTimeline, settings, statusProgress, ct);
        }

        progress?.Report(0.98);

        // 10. Cleanup temp file
        try { File.Delete(tempVideoPath); } catch { /* non-fatal */ }

        progress?.Report(1.0);
    }

    internal static FFmpegVideoEncoderSettings CreateEncoderSettings(ExportEncoderPlan encoderPlan)
    {
        ArgumentNullException.ThrowIfNull(encoderPlan);
        return new FFmpegVideoEncoderSettings(
            encoderPlan.FfmpegCodecName,
            encoderPlan.StatusLabel,
            encoderPlan.UsesHardware);
    }

    internal async Task<ExportEncodingAttemptOutcome> ExecuteEncodeWithFallbackAsync(
        ExportEncoderPlan encoderPlan,
        string tempVideoPath,
        IProgress<ExportStatusUpdate>? statusProgress,
        Func<FFmpegVideoEncoderSettings, string, CancellationToken, Task> encodeAttempt,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(encoderPlan);
        ArgumentNullException.ThrowIfNull(tempVideoPath);
        ArgumentNullException.ThrowIfNull(encodeAttempt);

        var selectedEncoderSettings = CreateEncoderSettings(encoderPlan);
        TryDeleteFile(tempVideoPath);
        statusProgress?.Report(new(
            $"Exporting with {selectedEncoderSettings.StatusLabel}.",
            selectedEncoderSettings.StatusLabel));

        try
        {
            await encodeAttempt(selectedEncoderSettings, tempVideoPath, ct);
            return new ExportEncodingAttemptOutcome(selectedEncoderSettings, UsedSoftwareFallback: false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (encoderPlan.AllowsSoftwareFallback && selectedEncoderSettings.UsesHardware)
        {
            Debug.WriteLine(
                $"[ExportPipeline] Hardware export failed using {selectedEncoderSettings.CodecName}: {ex}");

            TryDeleteFile(tempVideoPath);

            var softwareEncoderSettings = FFmpegVideoEncoderSettings.SoftwareX264;
            statusProgress?.Report(new(
                "Hardware encoder failed, retrying with software H.264 encoder.",
                softwareEncoderSettings.StatusLabel));

            try
            {
                await encodeAttempt(softwareEncoderSettings, tempVideoPath, ct);
                return new ExportEncodingAttemptOutcome(softwareEncoderSettings, UsedSoftwareFallback: true);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception retryEx)
            {
                TryDeleteFile(tempVideoPath);
                throw new InvalidOperationException(
                    $"Hardware export with {selectedEncoderSettings.StatusLabel} failed, and the software retry also failed: {retryEx.Message}",
                    retryEx);
            }
        }
    }

    private Task EncodeVideoAttemptAsync(
        RecordingSessionData session,
        ExportSettings settings,
        ExportRenderPlan renderPlan,
        TimelineMapper timelineMapper,
        CursorPresentationResolver cursorPresentation,
        ZoomKeyframeGenerator zoomer,
        WebcamLayoutDocument webcamLayout,
        int fps,
        int expectedFrames,
        string outputPath,
        FFmpegVideoEncoderSettings encoderSettings,
        IProgress<double>? progress,
        CancellationToken ct)
    {
        var meta = session.Metadata;
        var webcamLayoutResolver = new WebcamLayoutTimelineResolver(webcamLayout);
        using var compositor = new FrameCompositor(meta.Width, meta.Height, settings, renderPlan.LayoutPlan);
        int canvasW = renderPlan.OutputWidth;
        int canvasH = renderPlan.OutputHeight;
        byte[] outputBuffer = new byte[canvasW * canvasH * 4];

        FFmpegFrameReader? reader = null;
        SequentialFrameCursor? screenCursor = null;
        SegmentedPrimaryVideoCursor? segmentedScreenCursor = null;
        if (session.UsesSegmentedPrimaryVideo)
        {
            segmentedScreenCursor = new SegmentedPrimaryVideoCursor(session, meta.Width, meta.Height, fps);
        }
        else
        {
            reader = new FFmpegFrameReader(session.ScreenVideoPath, meta.Width, meta.Height, fps);
            screenCursor = new SequentialFrameCursor(reader, meta.Width * meta.Height * 4);
            if (!screenCursor.HasFrame)
                throw new InvalidOperationException("screen.mp4 did not yield any frames.");
        }

        using var encoder = _encoderFactory(encoderSettings);
        encoder.Initialize(outputPath, canvasW, canvasH, fps, settings.OutputBitrateMbps * 1_000_000);

        double actualVideoDurationMs = FFmpegFrameReader.ProbeVideoDurationMs(session.ScreenVideoPath);
        double stretchFactor = 1.0;
        if (actualVideoDurationMs > 0 && meta.DurationMs > 0)
        {
            stretchFactor = meta.DurationMs / actualVideoDurationMs;
            if (Math.Abs(stretchFactor - 1.0) > 0.05)
            {
                Debug.WriteLine(
                    $"[ExportPipeline] Recording drift detected: " +
                    $"video={actualVideoDurationMs:F0}ms session={meta.DurationMs:F0}ms " +
                    $"stretchFactor={stretchFactor:F4}");
            }
        }

        bool hasWebcam = settings.WebcamPipEnabled
            && session.Capabilities.SupportsContinuousWebcamVideo
            && session.WebcamVideoPath != null
            && meta.WebcamCaptured;
        bool hasSegmentedWebcam = settings.WebcamPipEnabled
            && session.UsesSegmentedPrimaryVideo
            && meta.WebcamCaptured;

        FFmpegFrameReader? webcamReader = null;
        SequentialFrameCursor? webcamCursor = null;
        SegmentedWebcamCursor? segmentedWebcamCursor = null;
        double webcamStartOffsetMs = 0;

        if (hasWebcam)
        {
            int webcamW = meta.WebcamWidth > 0 ? meta.WebcamWidth : 640;
            int webcamH = meta.WebcamHeight > 0 ? meta.WebcamHeight : 480;
            int webcamFps = meta.WebcamFps > 0 ? meta.WebcamFps : 30;

            webcamStartOffsetMs = meta.WebcamStartOffsetTicks > 0 && meta.ClockFrequency > 0
                ? meta.WebcamStartOffsetTicks / (meta.ClockFrequency / 1000.0)
                : 0.0;

            webcamReader = new FFmpegFrameReader(
                session.WebcamVideoPath!,
                webcamW,
                webcamH,
                webcamFps);
            webcamCursor = new SequentialFrameCursor(webcamReader, webcamW * webcamH * 4);
            if (!webcamCursor.HasFrame)
            {
                hasWebcam = false;
                webcamReader.Dispose();
                webcamReader = null;
                webcamCursor = null;
            }
            else
            {
                compositor.SetupWebcamRenderer(webcamW, webcamH);
            }
        }
        else if (hasSegmentedWebcam)
        {
            int webcamW = meta.WebcamWidth > 0 ? meta.WebcamWidth : 640;
            int webcamH = meta.WebcamHeight > 0 ? meta.WebcamHeight : 480;
            int webcamFps = meta.WebcamFps > 0 ? meta.WebcamFps : 30;
            segmentedWebcamCursor = new SegmentedWebcamCursor(session.Spans, webcamW, webcamH, webcamFps);
            compositor.SetupWebcamRenderer(webcamW, webcamH);
        }

        try
        {
            for (int frameIndex = 0; frameIndex < expectedFrames; frameIndex++)
            {
                ct.ThrowIfCancellationRequested();

                double editedMs = frameIndex * 1000.0 / fps;
                double sourceSessionMs = timelineMapper.MapEditedToSource(editedMs);
                ReadOnlySpan<byte> screenFrame;
                if (segmentedScreenCursor is not null)
                {
                    screenFrame = segmentedScreenCursor.GetFrame(sourceSessionMs);
                }
                else
                {
                    double screenDecodeMs = stretchFactor > 0 ? sourceSessionMs / stretchFactor : sourceSessionMs;
                    screenCursor!.AdvanceTo(screenDecodeMs);
                    screenFrame = screenCursor.CurrentFrame;
                }

                if (hasWebcam && webcamCursor != null)
                    webcamCursor.AdvanceTo(Math.Max(0, sourceSessionMs - webcamStartOffsetMs));

                var cursorState = cursorPresentation.Resolve(sourceSessionMs, editedMs);
                var zoomState = zoomer.GetZoomState(editedMs);
                var activeClicks = GetActiveClickIndicators(
                    session.ClickEvents,
                    sourceSessionMs,
                    settings);
                string? keyboardHud = GetActiveKeyboardHud(
                    session.KeyboardEvents,
                sourceSessionMs,
                settings);
                var webcamMode = webcamLayoutResolver.Resolve(editedMs);

                compositor.ComposeFrame(
                    screenFrame,
                    cursorState,
                    zoomState,
                    activeClicks,
                    keyboardHud,
                    hasWebcam && webcamCursor != null
                        ? webcamCursor.CurrentFrame
                        : hasSegmentedWebcam && segmentedWebcamCursor is not null && segmentedWebcamCursor.TryGetFrame(sourceSessionMs, out ReadOnlySpan<byte> segmentedWebcamFrame)
                            ? segmentedWebcamFrame
                            : ReadOnlySpan<byte>.Empty,
                    webcamMode,
                    outputBuffer);

                long ptsHns = (long)(editedMs * 10_000);
                encoder.WriteFrame(new FrameData(outputBuffer, ptsHns, canvasW, canvasH));

                progress?.Report(Math.Min(0.85, (double)frameIndex / expectedFrames * 0.85));
            }

            encoder.FinalizeFile();
        }
        finally
        {
            segmentedWebcamCursor?.Dispose();
            webcamReader?.Dispose();
            segmentedScreenCursor?.Dispose();
            reader?.Dispose();
        }

        return Task.CompletedTask;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ExportPipeline] Failed to delete temporary file '{path}': {ex.Message}");
        }
    }

    private static IExportVideoEncoder CreateExportEncoder(FFmpegVideoEncoderSettings encoderSettings)
        => new FFmpegExportVideoEncoder(encoderSettings);

    internal sealed record ExportEncodingAttemptOutcome(
        FFmpegVideoEncoderSettings EncoderSettings,
        bool UsedSoftwareFallback);

    internal interface IExportVideoEncoder : IDisposable
    {
        void Initialize(string outputPath, int width, int height, int fps, int bitrateBps);
        void WriteFrame(FrameData frame);
        void FinalizeFile();
    }

    private sealed class FFmpegExportVideoEncoder : IExportVideoEncoder
    {
        private readonly FFmpegEncoder _encoder = new();
        private readonly FFmpegVideoEncoderSettings _encoderSettings;

        public FFmpegExportVideoEncoder(FFmpegVideoEncoderSettings encoderSettings)
        {
            _encoderSettings = encoderSettings ?? throw new ArgumentNullException(nameof(encoderSettings));
        }

        public void Initialize(string outputPath, int width, int height, int fps, int bitrateBps)
            => _encoder.Initialize(outputPath, width, height, fps, bitrateBps, _encoderSettings);

        public void WriteFrame(FrameData frame) => _encoder.WriteFrame(frame);

        public void FinalizeFile() => _encoder.FinalizeFile();

        public void Dispose() => _encoder.Dispose();
    }

    private static string? GetActiveKeyboardHud(
        KeyboardEventData[] events, double timestampMs, ExportSettings settings)
    {
        if (!settings.KeyboardHudEnabled || events.Length == 0)
            return null;

        // Scan backwards to find the most recent KEY-DOWN event with a modifier
        KeyboardEventData? latestDown = null;
        for (int i = events.Length - 1; i >= 0; i--)
        {
            var ev = events[i];
            if (!ev.IsDown) continue;
            if (ev.TimestampMs > timestampMs) continue;  // future event

            bool hasModifier = ev.Ctrl || ev.Shift || ev.Alt || ev.Win;
            bool isModifierKey = ev.VkCode is 0x10 or 0x11 or 0x12
                              or 0x5B or 0x5C
                              or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

            // Skip modifier-only events (we want Ctrl+S, not just "Ctrl" alone)
            if (isModifierKey && !hasModifier) continue;
            // For a non-modifier key, require at least one modifier
            if (!isModifierKey && !hasModifier) continue;

            latestDown = ev;
            break;
        }

        if (latestDown is null) return null;

        var down = latestDown.Value;

        // Find matching KEY-UP for this vkCode after the down event
        double? upTimestampMs = null;
        for (int i = 0; i < events.Length; i++)
        {
            var ev = events[i];
            if (ev.IsDown) continue;
            if (ev.VkCode != down.VkCode) continue;
            if (ev.TimestampMs < down.TimestampMs) continue;
            upTimestampMs = ev.TimestampMs;
            break;
        }

        // Determine visibility window
        if (upTimestampMs.HasValue)
        {
            // Key was released — HUD stays visible for HudDurationMs after release
            if (timestampMs > upTimestampMs.Value + settings.KeyboardHudDurationMs)
                return null;
        }
        // else: key still held — HUD is always visible

        // Build display string: "Ctrl + Shift + S"
        var parts = new List<string>(4);
        if (down.Ctrl)  parts.Add("Ctrl");
        if (down.Shift) parts.Add("Shift");
        if (down.Alt)   parts.Add("Alt");
        if (down.Win)   parts.Add("Win");

        // Don't duplicate modifier name if the key itself is a modifier
        bool isModKey = down.VkCode is 0x10 or 0x11 or 0x12
                      or 0x5B or 0x5C
                      or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;
        if (!isModKey)
            parts.Add(down.KeyLabel);

        return string.Join(" + ", parts);
    }

    private static ClickIndicatorState[] GetActiveClickIndicators(
        ClickEventData[] clicks, double timestampMs, ExportSettings settings)
    {
        if (!settings.ClickIndicatorEnabled || clicks.Length == 0)
            return Array.Empty<ClickIndicatorState>();

        double durationMs = settings.ClickIndicatorDurationMs;
        var active = new List<ClickIndicatorState>();

        foreach (var click in clicks)
        {
            if (!click.IsDown) continue;
            double elapsed = timestampMs - click.TimestampMs;
            if (elapsed < 0 || elapsed > durationMs) continue;

            float progress = (float)(elapsed / durationMs);
            active.Add(new ClickIndicatorState(click.X, click.Y, progress));
        }

        return active.ToArray();
    }

    private static async Task MuxAudioVideoAsync(
        string videoPath,
        RecordingSessionData session,
        string outputPath,
        CompiledTimeline timeline,
        ExportSettings settings,
        IProgress<ExportStatusUpdate>? statusProgress,
        CancellationToken ct)
    {
        string ffmpegPath = ResolveFfmpegPath();
        var audioPlan = AudioExportPlanBuilder.Build(session, timeline, settings);
        if (audioPlan.Warnings is { Count: > 0 })
        {
            statusProgress?.Report(new(string.Join(" ", audioPlan.Warnings), string.Empty));
        }

        string args = BuildMuxArguments(videoPath, outputPath, audioPlan);
        await RunFfmpegAsync(ffmpegPath, args, ct);
    }

    internal static string BuildMuxArguments(
        string videoPath,
        string outputPath,
        AudioExportPlan audioPlan)
    {
        ArgumentNullException.ThrowIfNull(videoPath);
        ArgumentNullException.ThrowIfNull(outputPath);
        ArgumentNullException.ThrowIfNull(audioPlan);

        if (!audioPlan.HasAudio)
            return $"-y -i \"{videoPath}\" -c:v copy \"{outputPath}\"";

        var sb = new StringBuilder("-y ");
        sb.Append($"-i \"{videoPath}\" ");

        foreach (var input in audioPlan.Inputs)
        {
            if (input.LoopEnabled)
                sb.Append("-stream_loop -1 ");

            sb.Append($"-i \"{input.Path}\" ");
        }

        sb.Append($"-filter_complex \"{audioPlan.FilterComplex}\" ");
        sb.Append($"-map 0:v -map \"[{audioPlan.FinalLabel}]\" ");
        sb.Append("-c:v copy -c:a aac -b:a 192k -movflags +faststart ");
        sb.Append($"\"{outputPath}\"");
        return sb.ToString();
    }

    private static async Task ExportGifAsync(
        string videoPath, string outputPath, GifExportSettings settings, CancellationToken ct)
    {
        await GifExportTranscoder.TranscodeAsync(ResolveFfmpegPath(), videoPath, outputPath, settings, ct);
    }

    internal static async Task RunFfmpegAsync(
        string ffmpegPath, string args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start ffmpeg mux process.");

        // Drain stderr asynchronously
        _ = Task.Run(async () =>
        {
            string? line;
            while ((line = await process.StandardError.ReadLineAsync()) != null)
                Debug.WriteLine($"[ffmpeg-mux] {line}");
        });

        // Wait for completion with cancellation support
        using var reg = ct.Register(() =>
        {
            try { process.Kill(); } catch { }
        });

        await Task.Run(() => process.WaitForExit(), ct);

        if (!ct.IsCancellationRequested && process.ExitCode != 0)
            throw new InvalidOperationException(
                $"ffmpeg exited with code {process.ExitCode}. Args: {args}");
    }
}
