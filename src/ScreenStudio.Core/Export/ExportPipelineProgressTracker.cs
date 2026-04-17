namespace ScreenStudio.Core.Export;

internal sealed class ExportPipelineProgressTracker
{
    private readonly object _gate = new();
    private readonly IProgress<double>? _progress;
    private readonly IProgress<ExportStatusUpdate>? _statusProgress;
    private readonly int _totalFrames;
    private ExportPipelineProgressSnapshot _snapshot;
    private double _lastReportedProgress;

    public ExportPipelineProgressTracker(
        int totalFrames,
        IProgress<double>? progress,
        IProgress<ExportStatusUpdate>? statusProgress)
    {
        _totalFrames = Math.Max(1, totalFrames);
        _progress = progress;
        _statusProgress = statusProgress;
        _snapshot = new ExportPipelineProgressSnapshot(
            ExportPipelineStage.Setup,
            AttemptIndex: 1,
            ActiveEncoderLabel: "export encoder",
            TotalFrames: _totalFrames,
            DecodedFrames: 0,
            CompositedFrames: 0,
            EncodedFrames: 0,
            FinalizeProgress: 0,
            UsedSoftwareFallback: false,
            Message: "Preparing export.");
    }

    public ExportPipelineProgressSnapshot Snapshot
    {
        get
        {
            lock (_gate)
                return _snapshot;
        }
    }

    public void ReportSetupStarted(string message)
        => UpdateSnapshot(
            snapshot => snapshot with
            {
                Stage = ExportPipelineStage.Setup,
                Message = message,
            },
            reportStatus: true);

    public void ReportAttemptStarted(string activeEncoderLabel, int attemptIndex, bool usedSoftwareFallback, string message)
        => UpdateSnapshot(
            snapshot => snapshot with
            {
                Stage = ExportPipelineStage.Decode,
                AttemptIndex = attemptIndex,
                ActiveEncoderLabel = activeEncoderLabel,
                UsedSoftwareFallback = usedSoftwareFallback,
                DecodedFrames = 0,
                CompositedFrames = 0,
                EncodedFrames = 0,
                FinalizeProgress = 0,
                Message = message,
            },
            reportStatus: true);

    public void ReportFrameDecoded(int completedFrames)
        => UpdateFrameCounts(decodedFrames: completedFrames);

    public void ReportFrameComposited(int completedFrames)
        => UpdateFrameCounts(compositedFrames: completedFrames);

    public void ReportFrameEncoded(int completedFrames)
        => UpdateFrameCounts(encodedFrames: completedFrames);

    public void ReportFinalizeStarted(string message)
        => UpdateSnapshot(
            snapshot => snapshot with
            {
                Stage = ExportPipelineStage.Finalize,
                FinalizeProgress = 0,
                Message = message,
            },
            reportStatus: true);

    public void ReportFinalizeProgress(double finalizeProgress, string? message = null)
        => UpdateSnapshot(
            snapshot => snapshot with
            {
                Stage = ExportPipelineStage.Finalize,
                FinalizeProgress = Math.Clamp(finalizeProgress, 0.0, 1.0),
                Message = message ?? snapshot.Message,
            },
            reportStatus: message is not null);

    public void ReportCompleted(string message)
        => UpdateSnapshot(
            snapshot => snapshot with
            {
                Stage = ExportPipelineStage.Completed,
                DecodedFrames = _totalFrames,
                CompositedFrames = _totalFrames,
                EncodedFrames = _totalFrames,
                FinalizeProgress = 1.0,
                Message = message,
            },
            reportStatus: true);

    private int ClampFrameCount(int completedFrames)
        => Math.Max(0, Math.Min(_totalFrames, completedFrames));

    private void UpdateFrameCounts(
        int? decodedFrames = null,
        int? compositedFrames = null,
        int? encodedFrames = null)
    {
        UpdateSnapshot(
            snapshot =>
            {
                int nextDecoded = Math.Max(snapshot.DecodedFrames, ClampFrameCount(decodedFrames ?? snapshot.DecodedFrames));
                int nextComposited = Math.Max(snapshot.CompositedFrames, ClampFrameCount(compositedFrames ?? snapshot.CompositedFrames));
                int nextEncoded = Math.Max(snapshot.EncodedFrames, ClampFrameCount(encodedFrames ?? snapshot.EncodedFrames));
                ExportPipelineStage stage = DetermineActiveStage(snapshot.TotalFrames, nextDecoded, nextComposited, nextEncoded);

                return snapshot with
                {
                    Stage = stage,
                    DecodedFrames = nextDecoded,
                    CompositedFrames = nextComposited,
                    EncodedFrames = nextEncoded,
                };
            });
    }

    private static ExportPipelineStage DetermineActiveStage(
        int totalFrames,
        int decodedFrames,
        int compositedFrames,
        int encodedFrames)
    {
        if (encodedFrames < compositedFrames)
            return ExportPipelineStage.Encode;

        if (compositedFrames < decodedFrames)
            return ExportPipelineStage.Composite;

        if (decodedFrames < totalFrames)
            return ExportPipelineStage.Decode;

        if (encodedFrames < totalFrames)
            return ExportPipelineStage.Encode;

        return ExportPipelineStage.Encode;
    }

    private void UpdateSnapshot(
        Func<ExportPipelineProgressSnapshot, ExportPipelineProgressSnapshot> updater,
        bool reportStatus = false)
    {
        lock (_gate)
        {
            ExportPipelineProgressSnapshot snapshot = updater(_snapshot);
            _snapshot = snapshot;
            double progress = Math.Max(_lastReportedProgress, snapshot.OverallProgress);
            _lastReportedProgress = progress;

            _progress?.Report(progress);

            if (!reportStatus && _statusProgress is null)
                return;

            _statusProgress?.Report(new ExportStatusUpdate(
                snapshot.Message,
                snapshot.ActiveEncoderLabel,
                snapshot.Stage,
                snapshot.AttemptIndex,
                progress,
                snapshot.TotalFrames,
                snapshot.DecodedFrames,
                snapshot.CompositedFrames,
                snapshot.EncodedFrames,
                snapshot.UsedSoftwareFallback));
        }
    }
}
