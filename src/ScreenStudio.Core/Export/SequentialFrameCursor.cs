namespace ScreenStudio.Core.Export;

/// <summary>
/// Keeps a forward-only decoded frame buffer aligned to a monotonically increasing target timestamp.
/// </summary>
public sealed class SequentialFrameCursor
{
    private readonly FFmpegFrameReader _reader;
    private readonly byte[] _currentFrame;
    private readonly byte[] _stagingFrame;

    public SequentialFrameCursor(FFmpegFrameReader reader, int frameBufferSize)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _currentFrame = new byte[frameBufferSize];
        _stagingFrame = new byte[frameBufferSize];

        HasFrame = _reader.ReadFrame(_currentFrame);
        CurrentFrameIndex = 0;
        CurrentTimestampMs = 0;
    }

    public bool HasFrame { get; private set; }

    public int CurrentFrameIndex { get; private set; }

    public double CurrentTimestampMs { get; private set; }

    public ReadOnlySpan<byte> CurrentFrame => _currentFrame;

    public void AdvanceTo(double targetTimestampMs)
    {
        if (!HasFrame)
            return;

        while (true)
        {
            double nextTimestampMs = _reader.FrameTimestampMs(CurrentFrameIndex + 1);
            if (nextTimestampMs > targetTimestampMs)
                break;

            if (!_reader.ReadFrame(_stagingFrame))
                break;

            Buffer.BlockCopy(_stagingFrame, 0, _currentFrame, 0, _currentFrame.Length);
            CurrentFrameIndex++;
            CurrentTimestampMs = nextTimestampMs;
        }
    }
}
