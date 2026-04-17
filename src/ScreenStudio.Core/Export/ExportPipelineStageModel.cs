using System.Threading.Channels;
using ScreenStudio.Core.Capture;

namespace ScreenStudio.Core.Export;

public enum ExportPipelineStage
{
    Setup,
    Decode,
    Composite,
    Encode,
    Finalize,
    Completed,
}

internal sealed record ExportPipelineProgressSnapshot(
    ExportPipelineStage Stage,
    int AttemptIndex,
    string ActiveEncoderLabel,
    int TotalFrames,
    int DecodedFrames,
    int CompositedFrames,
    int EncodedFrames,
    double FinalizeProgress,
    bool UsedSoftwareFallback,
    string Message)
{
    public double OverallProgress
    {
        get
        {
            if (Stage == ExportPipelineStage.Completed)
                return 1.0;

            double total = Math.Max(1, TotalFrames);
            double setupWeight = 0.02;
            double decodeWeight = 0.26;
            double compositeWeight = 0.26;
            double encodeWeight = 0.36;
            double finalizeWeight = 0.10;

            double progress = setupWeight
                + (DecodedFrames / total) * decodeWeight
                + (CompositedFrames / total) * compositeWeight
                + (EncodedFrames / total) * encodeWeight
                + Math.Clamp(FinalizeProgress, 0.0, 1.0) * finalizeWeight;

            return Math.Clamp(progress, 0.0, 1.0);
        }
    }
}

internal sealed class ExportPipelineStageQueue<T> where T : class, IDisposable
{
    private readonly Channel<T> _channel;

    public ExportPipelineStageQueue(int capacity)
    {
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity));

        _channel = Channel.CreateBounded<T>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
        });
    }

    public ValueTask WriteAsync(T item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        return _channel.Writer.WriteAsync(item, cancellationToken);
    }

    public IAsyncEnumerable<T> ReadAllAsync(CancellationToken cancellationToken)
        => _channel.Reader.ReadAllAsync(cancellationToken);

    public void Complete(Exception? error = null)
        => _channel.Writer.TryComplete(error);

    public void DisposePendingItems()
    {
        while (_channel.Reader.TryRead(out T? item))
            item.Dispose();
    }
}

internal sealed class DecodedFramePacket : IDisposable
{
    public DecodedFramePacket(
        int frameIndex,
        double editedMs,
        double sourceSessionMs,
        long ptsHns,
        ExportOwnedBuffer primaryFrame,
        ExportOwnedBuffer? webcamFrame)
    {
        FrameIndex = frameIndex;
        EditedMs = editedMs;
        SourceSessionMs = sourceSessionMs;
        PtsHns = ptsHns;
        PrimaryFrame = primaryFrame ?? throw new ArgumentNullException(nameof(primaryFrame));
        WebcamFrame = webcamFrame;
    }

    public int FrameIndex { get; }

    public double EditedMs { get; }

    public double SourceSessionMs { get; }

    public long PtsHns { get; }

    public ExportOwnedBuffer PrimaryFrame { get; }

    public ExportOwnedBuffer? WebcamFrame { get; }

    public void Dispose()
    {
        WebcamFrame?.Dispose();
        PrimaryFrame.Dispose();
    }
}

internal sealed class CompositedFramePacket : IDisposable
{
    public CompositedFramePacket(
        int frameIndex,
        long ptsHns,
        int width,
        int height,
        ExportOwnedBuffer outputFrame)
    {
        FrameIndex = frameIndex;
        PtsHns = ptsHns;
        Width = width;
        Height = height;
        OutputFrame = outputFrame ?? throw new ArgumentNullException(nameof(outputFrame));
    }

    public int FrameIndex { get; }

    public long PtsHns { get; }

    public int Width { get; }

    public int Height { get; }

    public ExportOwnedBuffer OutputFrame { get; }

    public FrameData ToFrameData()
        => new(OutputFrame.Buffer, PtsHns, Width, Height, OutputFrame.Length);

    public void Dispose()
        => OutputFrame.Dispose();
}
