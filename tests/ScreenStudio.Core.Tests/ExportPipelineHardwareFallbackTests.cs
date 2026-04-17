using ScreenStudio.Core.Encoding;
using ScreenStudio.Core.Export;

namespace ScreenStudio.Core.Tests;

public class ExportPipelineHardwareFallbackTests
{
    [Fact]
    public async Task ExecuteEncodeWithFallbackAsync_DoesNotRetryWhenInitialPlanIsSoftware()
    {
        var pipeline = new ExportPipeline();
        var plan = CreateEncoderPlan(ExportVideoEncoderKind.SoftwareX264, hardwareAvailable: false);
        int attemptCount = 0;
        var tracker = new ExportPipelineProgressTracker(10, progress: null, statusProgress: null);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            pipeline.ExecuteEncodeWithFallbackAsync(
                plan,
                Path.GetTempFileName(),
                tracker,
                (encoderSettings, _, _) =>
                {
                    attemptCount++;
                    throw new InvalidOperationException($"failed with {encoderSettings.CodecName}");
                },
                CancellationToken.None));

        Assert.Equal(1, attemptCount);
    }

    [Fact]
    public async Task ExecuteEncodeWithFallbackAsync_RetriesOnceWithSoftwareAfterHardwareFailure()
    {
        var pipeline = new ExportPipeline();
        var plan = CreateEncoderPlan(ExportVideoEncoderKind.H264Nvenc, hardwareAvailable: true);
        int attemptCount = 0;
        var statusUpdates = new List<ExportStatusUpdate>();
        var tracker = new ExportPipelineProgressTracker(
            10,
            progress: null,
            new CallbackProgress<ExportStatusUpdate>(statusUpdates.Add));

        var outcome = await pipeline.ExecuteEncodeWithFallbackAsync(
            plan,
            Path.GetTempFileName(),
            tracker,
            (encoderSettings, _, _) =>
            {
                attemptCount++;
                if (encoderSettings.UsesHardware)
                    throw new InvalidOperationException("hardware failed");

                return Task.CompletedTask;
            },
            CancellationToken.None);

        Assert.Equal(2, attemptCount);
        Assert.True(outcome.UsedSoftwareFallback);
        Assert.Equal("libx264", outcome.EncoderSettings.CodecName);
        Assert.Contains(statusUpdates, update => update.Message.Contains("retrying with software", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(statusUpdates, update => update.AttemptIndex == 2 && update.UsedSoftwareFallback);
    }

    [Fact]
    public async Task ExecuteEncodeWithFallbackAsync_ThrowsWhenHardwareAndSoftwareRetryBothFail()
    {
        var pipeline = new ExportPipeline();
        var plan = CreateEncoderPlan(ExportVideoEncoderKind.H264Nvenc, hardwareAvailable: true);
        int attemptCount = 0;
        var tracker = new ExportPipelineProgressTracker(10, progress: null, statusProgress: null);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            pipeline.ExecuteEncodeWithFallbackAsync(
                plan,
                Path.GetTempFileName(),
                tracker,
                (encoderSettings, _, _) =>
                {
                    attemptCount++;
                    throw new InvalidOperationException($"failed with {encoderSettings.CodecName}");
                },
                CancellationToken.None));

        Assert.Equal(2, attemptCount);
        Assert.Contains("software retry also failed", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CreateEncoderSettings_UsesExecutionFieldsFromEncoderPlan()
    {
        var plan = CreateEncoderPlan(ExportVideoEncoderKind.H264Amf, hardwareAvailable: true);

        var settings = ExportPipeline.CreateEncoderSettings(plan);

        Assert.Equal("h264_amf", settings.CodecName);
        Assert.Equal("AMD hardware encoder", settings.StatusLabel);
        Assert.True(settings.UsesHardware);
    }

    private static ExportEncoderPlan CreateEncoderPlan(ExportVideoEncoderKind kind, bool hardwareAvailable)
    {
        var snapshot = new HardwareEncoderCapabilitySnapshot(
            Adapters: Array.Empty<GraphicsAdapterInfo>(),
            ProbeResults: Array.Empty<HardwareEncoderProbeResult>(),
            SelectedEncoderKind: kind,
            HardwareAvailable: hardwareAvailable);

        return new ExportEncoderPlan(kind, hardwareAvailable, snapshot);
    }

    private sealed class CallbackProgress<T> : IProgress<T>
    {
        private readonly Action<T> _callback;

        public CallbackProgress(Action<T> callback)
        {
            _callback = callback;
        }

        public void Report(T value) => _callback(value);
    }
}
