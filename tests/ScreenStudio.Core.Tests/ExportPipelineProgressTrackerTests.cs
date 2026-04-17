using ScreenStudio.Core.Export;

namespace ScreenStudio.Core.Tests;

public sealed class ExportPipelineProgressTrackerTests
{
    [Fact]
    public void ProgressTracker_ReportsMonotonicStageDrivenProgress()
    {
        var progressValues = new List<double>();
        var statusUpdates = new List<ExportStatusUpdate>();
        var tracker = new ExportPipelineProgressTracker(
            totalFrames: 4,
            new CallbackProgress<double>(progressValues.Add),
            new CallbackProgress<ExportStatusUpdate>(statusUpdates.Add));

        tracker.ReportSetupStarted("Preparing export.");
        tracker.ReportAttemptStarted("NVIDIA hardware encoder", attemptIndex: 1, usedSoftwareFallback: false, "Exporting with NVIDIA hardware encoder.");
        tracker.ReportFrameDecoded(1);
        tracker.ReportFrameComposited(1);
        tracker.ReportFrameEncoded(1);
        tracker.ReportFinalizeStarted("Finalizing export.");
        tracker.ReportFinalizeProgress(0.5);
        tracker.ReportCompleted("Export complete.");

        Assert.NotEmpty(progressValues);
        for (int i = 1; i < progressValues.Count; i++)
            Assert.True(progressValues[i] >= progressValues[i - 1], "Progress must be monotonic.");

        Assert.Contains(statusUpdates, update => update.DecodedFrames == 1);
        Assert.Contains(statusUpdates, update => update.CompositedFrames == 1);
        Assert.Contains(statusUpdates, update => update.EncodedFrames == 1);
        Assert.Contains(statusUpdates, update => update.Stage == ExportPipelineStage.Finalize);
        Assert.Equal(ExportPipelineStage.Completed, statusUpdates[^1].Stage);
        Assert.Equal(1.0, progressValues[^1], 3);
    }

    [Fact]
    public void ProgressTracker_ResetsFrameCountsForFallbackAttempt()
    {
        var statusUpdates = new List<ExportStatusUpdate>();
        var tracker = new ExportPipelineProgressTracker(
            totalFrames: 3,
            progress: null,
            new CallbackProgress<ExportStatusUpdate>(statusUpdates.Add));

        tracker.ReportAttemptStarted("NVIDIA hardware encoder", attemptIndex: 1, usedSoftwareFallback: false, "Exporting with NVIDIA hardware encoder.");
        tracker.ReportFrameDecoded(3);
        tracker.ReportFrameComposited(3);
        tracker.ReportFrameEncoded(2);

        tracker.ReportAttemptStarted("Software H.264 encoder", attemptIndex: 2, usedSoftwareFallback: true, "Hardware encoder failed, retrying with software H.264 encoder.");

        var retryUpdate = statusUpdates[^1];
        Assert.Equal(ExportPipelineStage.Decode, retryUpdate.Stage);
        Assert.Equal(2, retryUpdate.AttemptIndex);
        Assert.True(retryUpdate.UsedSoftwareFallback);
        Assert.Equal(0, retryUpdate.DecodedFrames);
        Assert.Equal(0, retryUpdate.CompositedFrames);
        Assert.Equal(0, retryUpdate.EncodedFrames);
    }

    [Fact]
    public async Task ProgressTracker_RemainsMonotonicUnderConcurrentStageUpdates()
    {
        var progressValues = new List<double>();
        var tracker = new ExportPipelineProgressTracker(
            totalFrames: 32,
            new CallbackProgress<double>(value =>
            {
                lock (progressValues)
                    progressValues.Add(value);
            }),
            statusProgress: null);

        tracker.ReportAttemptStarted("NVIDIA hardware encoder", attemptIndex: 1, usedSoftwareFallback: false, "Exporting with NVIDIA hardware encoder.");

        Task decodeTask = Task.Run(() =>
        {
            for (int i = 1; i <= 32; i++)
                tracker.ReportFrameDecoded(i);
        });

        Task compositeTask = Task.Run(() =>
        {
            for (int i = 1; i <= 32; i++)
                tracker.ReportFrameComposited(i);
        });

        Task encodeTask = Task.Run(() =>
        {
            for (int i = 1; i <= 32; i++)
                tracker.ReportFrameEncoded(i);
        });

        await Task.WhenAll(decodeTask, compositeTask, encodeTask);

        ExportPipelineProgressSnapshot snapshot = tracker.Snapshot;
        Assert.Equal(32, snapshot.DecodedFrames);
        Assert.Equal(32, snapshot.CompositedFrames);
        Assert.Equal(32, snapshot.EncodedFrames);

        lock (progressValues)
        {
            Assert.NotEmpty(progressValues);
            for (int i = 1; i < progressValues.Count; i++)
                Assert.True(progressValues[i] >= progressValues[i - 1], "Progress must remain monotonic.");
        }

        Assert.InRange(snapshot.OverallProgress, 0.89, 0.91);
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
