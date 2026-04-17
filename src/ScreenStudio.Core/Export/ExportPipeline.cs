using System.Diagnostics;
using System.Runtime.ExceptionServices;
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
        var progressTracker = new ExportPipelineProgressTracker(expectedFrames, progress, statusProgress);
        progressTracker.ReportSetupStarted("Preparing export.");

        // 6. Intermediate composited-video path (no audio)
        string tempVideoPath = Path.Combine(sessionDir, "_composited_temp.mp4");

        var encodingOutcome = await ExecuteEncodeWithFallbackAsync(
            encoderPlan,
            tempVideoPath,
            progressTracker,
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
                progressTracker,
                attemptCt),
            ct);

        ct.ThrowIfCancellationRequested();
        progressTracker.ReportFinalizeStarted(
            $"Finalizing export with {encodingOutcome.EncoderSettings.StatusLabel}.");

        // 9. Mux audio + composited video → final output
        if (renderPlan.IsGif)
        {
            await ExportGifAsync(tempVideoPath, outputPath, settings.Gif, ct);
        }
        else
        {
            await MuxAudioVideoAsync(tempVideoPath, session, outputPath, compiledTimeline, settings, statusProgress, ct);
        }

        progressTracker.ReportFinalizeProgress(0.9);

        // 10. Cleanup temp file
        try { File.Delete(tempVideoPath); } catch { /* non-fatal */ }

        progressTracker.ReportCompleted(
            $"Exported with {encodingOutcome.EncoderSettings.StatusLabel}.");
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
        ExportPipelineProgressTracker progressTracker,
        Func<FFmpegVideoEncoderSettings, string, CancellationToken, Task> encodeAttempt,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(encoderPlan);
        ArgumentNullException.ThrowIfNull(tempVideoPath);
        ArgumentNullException.ThrowIfNull(progressTracker);
        ArgumentNullException.ThrowIfNull(encodeAttempt);

        var selectedEncoderSettings = CreateEncoderSettings(encoderPlan);
        TryDeleteFile(tempVideoPath);
        progressTracker.ReportAttemptStarted(
            selectedEncoderSettings.StatusLabel,
            attemptIndex: 1,
            usedSoftwareFallback: false,
            $"Exporting with {selectedEncoderSettings.StatusLabel}.");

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
            progressTracker.ReportAttemptStarted(
                softwareEncoderSettings.StatusLabel,
                attemptIndex: 2,
                usedSoftwareFallback: true,
                "Hardware encoder failed, retrying with software H.264 encoder.");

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

    private async Task EncodeVideoAttemptAsync(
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
        ExportPipelineProgressTracker progressTracker,
        CancellationToken ct)
    {
        var meta = session.Metadata;
        int canvasW = renderPlan.OutputWidth;
        int canvasH = renderPlan.OutputHeight;
        int canvasBufferLength = checked(canvasW * canvasH * 4);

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

        bool supportsContinuousWebcam = settings.WebcamPipEnabled
            && session.Capabilities.SupportsContinuousWebcamVideo
            && session.WebcamVideoPath != null
            && meta.WebcamCaptured;
        bool supportsSegmentedWebcam = settings.WebcamPipEnabled
            && session.UsesSegmentedPrimaryVideo
            && meta.WebcamCaptured;
        using var pipelineCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        CancellationToken pipelineCt = pipelineCts.Token;
        var decodeQueue = new ExportPipelineStageQueue<DecodedFramePacket>(capacity: 2);
        var compositeQueue = new ExportPipelineStageQueue<CompositedFramePacket>(capacity: 2);

        Task decodeTask = Task.Run(async () =>
        {
            FFmpegFrameReader? reader = null;
            SequentialFrameCursor? screenCursor = null;
            SegmentedPrimaryVideoCursor? segmentedScreenCursor = null;
            FFmpegFrameReader? webcamReader = null;
            SequentialFrameCursor? webcamCursor = null;
            SegmentedWebcamCursor? segmentedWebcamCursor = null;

            try
            {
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

                bool hasContinuousWebcam = supportsContinuousWebcam;
                bool hasSegmentedWebcam = supportsSegmentedWebcam;
                double webcamStartOffsetMs = 0;

                if (hasContinuousWebcam)
                {
                    int webcamW = meta.WebcamWidth > 0 ? meta.WebcamWidth : 640;
                    int webcamH = meta.WebcamHeight > 0 ? meta.WebcamHeight : 480;
                    int webcamFps = meta.WebcamFps > 0 ? meta.WebcamFps : 30;

                    webcamStartOffsetMs = meta.WebcamStartOffsetTicks > 0 && meta.ClockFrequency > 0
                        ? meta.WebcamStartOffsetTicks / (meta.ClockFrequency / 1000.0)
                        : 0.0;

                    webcamReader = new FFmpegFrameReader(session.WebcamVideoPath!, webcamW, webcamH, webcamFps);
                    webcamCursor = new SequentialFrameCursor(webcamReader, webcamW * webcamH * 4);
                    if (!webcamCursor.HasFrame)
                    {
                        hasContinuousWebcam = false;
                        webcamReader.Dispose();
                        webcamReader = null;
                        webcamCursor = null;
                    }
                }
                else if (hasSegmentedWebcam)
                {
                    int webcamW = meta.WebcamWidth > 0 ? meta.WebcamWidth : 640;
                    int webcamH = meta.WebcamHeight > 0 ? meta.WebcamHeight : 480;
                    int webcamFps = meta.WebcamFps > 0 ? meta.WebcamFps : 30;
                    segmentedWebcamCursor = new SegmentedWebcamCursor(session.Spans, webcamW, webcamH, webcamFps);
                }

                for (int frameIndex = 0; frameIndex < expectedFrames; frameIndex++)
                {
                    pipelineCt.ThrowIfCancellationRequested();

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

                    long ptsHns = (long)(editedMs * 10_000);
                    var primaryFrame = ExportOwnedBuffer.Rent(screenFrame.Length);
                    primaryFrame.CopyFrom(screenFrame);

                    ExportOwnedBuffer? webcamFrame = null;
                    if (hasContinuousWebcam && webcamCursor is not null)
                    {
                        webcamCursor.AdvanceTo(Math.Max(0, sourceSessionMs - webcamStartOffsetMs));
                        webcamFrame = ExportOwnedBuffer.Rent(webcamCursor.CurrentFrame.Length);
                        webcamFrame.CopyFrom(webcamCursor.CurrentFrame);
                    }
                    else if (hasSegmentedWebcam && segmentedWebcamCursor is not null
                        && segmentedWebcamCursor.TryGetFrame(sourceSessionMs, out ReadOnlySpan<byte> segmentedWebcamFrame))
                    {
                        webcamFrame = ExportOwnedBuffer.Rent(segmentedWebcamFrame.Length);
                        webcamFrame.CopyFrom(segmentedWebcamFrame);
                    }

                    var packet = new DecodedFramePacket(
                        frameIndex,
                        editedMs,
                        sourceSessionMs,
                        ptsHns,
                        primaryFrame,
                        webcamFrame);

                    try
                    {
                        await decodeQueue.WriteAsync(packet, pipelineCt);
                        progressTracker.ReportFrameDecoded(frameIndex + 1);
                    }
                    catch
                    {
                        packet.Dispose();
                        throw;
                    }
                }
            }
            catch (OperationCanceledException) when (pipelineCt.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                decodeQueue.Complete(ex);
                compositeQueue.Complete(ex);
                pipelineCts.Cancel();
                throw;
            }
            finally
            {
                decodeQueue.Complete();
                segmentedWebcamCursor?.Dispose();
                webcamReader?.Dispose();
                segmentedScreenCursor?.Dispose();
                reader?.Dispose();
            }
        }, CancellationToken.None);

        Task compositeTask = Task.Run(async () =>
        {
            var webcamLayoutResolver = new WebcamLayoutTimelineResolver(webcamLayout);
            using var compositor = new FrameCompositor(meta.Width, meta.Height, settings, renderPlan.LayoutPlan);

            if (supportsContinuousWebcam || supportsSegmentedWebcam)
            {
                int webcamW = meta.WebcamWidth > 0 ? meta.WebcamWidth : 640;
                int webcamH = meta.WebcamHeight > 0 ? meta.WebcamHeight : 480;
                compositor.SetupWebcamRenderer(webcamW, webcamH);
            }

            try
            {
                await foreach (DecodedFramePacket decodedPacket in decodeQueue.ReadAllAsync(pipelineCt))
                {
                    using (decodedPacket)
                    {
                        var outputFrame = ExportOwnedBuffer.Rent(canvasBufferLength);
                        var cursorState = cursorPresentation.Resolve(decodedPacket.SourceSessionMs, decodedPacket.EditedMs);
                        var zoomState = zoomer.GetZoomState(decodedPacket.EditedMs);
                        var activeClicks = GetActiveClickIndicators(
                            session.ClickEvents,
                            decodedPacket.SourceSessionMs,
                            settings);
                        string? keyboardHud = GetActiveKeyboardHud(
                            session.KeyboardEvents,
                            decodedPacket.SourceSessionMs,
                            settings);
                        var webcamMode = webcamLayoutResolver.Resolve(decodedPacket.EditedMs);

                        compositor.ComposeFrame(
                            decodedPacket.PrimaryFrame.Span,
                            cursorState,
                            zoomState,
                            activeClicks,
                            keyboardHud,
                            decodedPacket.WebcamFrame is not null
                                ? decodedPacket.WebcamFrame.Span
                                : ReadOnlySpan<byte>.Empty,
                            webcamMode,
                            outputFrame.Buffer);

                        var packet = new CompositedFramePacket(
                            decodedPacket.FrameIndex,
                            decodedPacket.PtsHns,
                            canvasW,
                            canvasH,
                            outputFrame);

                        try
                        {
                            await compositeQueue.WriteAsync(packet, pipelineCt);
                            progressTracker.ReportFrameComposited(decodedPacket.FrameIndex + 1);
                        }
                        catch
                        {
                            packet.Dispose();
                            throw;
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (pipelineCt.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                compositeQueue.Complete(ex);
                pipelineCts.Cancel();
                throw;
            }
            finally
            {
                compositeQueue.Complete();
            }
        }, CancellationToken.None);

        Task encodeTask = Task.Run(async () =>
        {
            using var encoder = _encoderFactory(encoderSettings);
            encoder.Initialize(outputPath, canvasW, canvasH, fps, settings.OutputBitrateMbps * 1_000_000);

            try
            {
                await foreach (CompositedFramePacket compositedPacket in compositeQueue.ReadAllAsync(pipelineCt))
                {
                    using (compositedPacket)
                    {
                        pipelineCt.ThrowIfCancellationRequested();
                        encoder.WriteFrame(compositedPacket.ToFrameData());
                        progressTracker.ReportFrameEncoded(compositedPacket.FrameIndex + 1);
                    }
                }

                pipelineCt.ThrowIfCancellationRequested();
                encoder.FinalizeFile();
            }
            catch (OperationCanceledException) when (pipelineCt.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                pipelineCts.Cancel();
                throw;
            }
        }, CancellationToken.None);

        Exception? failure = null;
        try
        {
            await Task.WhenAll(decodeTask, compositeTask, encodeTask);
        }
        catch (Exception ex)
        {
            failure = ex;
            pipelineCts.Cancel();
            try
            {
                await Task.WhenAll(decodeTask, compositeTask, encodeTask);
            }
            catch
            {
            }
        }
        finally
        {
            decodeQueue.DisposePendingItems();
            compositeQueue.DisposePendingItems();
        }

        ct.ThrowIfCancellationRequested();

        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();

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
            statusProgress?.Report(new(
                string.Join(" ", audioPlan.Warnings),
                string.Empty,
                ExportPipelineStage.Finalize));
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
