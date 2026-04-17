namespace ScreenStudio.Core.Export;

internal sealed class SegmentedWebcamCursor : IDisposable
{
    private readonly IReadOnlyList<RecordingSessionSpanData> _spans;
    private readonly int _width;
    private readonly int _height;
    private readonly int _fps;
    private readonly int _frameBufferSize;

    private FFmpegFrameReader? _reader;
    private SequentialFrameCursor? _cursor;
    private RecordingSessionSpanData? _currentSpan;

    public SegmentedWebcamCursor(IReadOnlyList<RecordingSessionSpanData> spans, int width, int height, int fps)
    {
        _spans = spans;
        _width = width;
        _height = height;
        _fps = fps > 0 ? fps : 30;
        _frameBufferSize = width * height * 4;
    }

    public bool TryGetFrame(double sourceSessionMs, out ReadOnlySpan<byte> frame)
    {
        frame = ReadOnlySpan<byte>.Empty;
        RecordingSessionSpanData? span = ResolveSpan(sourceSessionMs);
        if (span?.WebcamVideoPath is null)
            return false;

        if (!ReferenceEquals(_currentSpan, span))
        {
            DisposeReader();
            _reader = new FFmpegFrameReader(span.WebcamVideoPath, _width, _height, _fps);
            _cursor = new SequentialFrameCursor(_reader, _frameBufferSize);
            if (!_cursor.HasFrame)
            {
                DisposeReader();
                return false;
            }

            _currentSpan = span;
        }

        double localTimelineMs = Math.Max(0, sourceSessionMs - span.StartOffsetMs - (span.WebcamStartOffsetMs ?? 0));
        _cursor!.AdvanceTo(localTimelineMs);
        frame = _cursor.CurrentFrame;
        return true;
    }

    private RecordingSessionSpanData? ResolveSpan(double sourceSessionMs)
    {
        for (int i = 0; i < _spans.Count; i++)
        {
            RecordingSessionSpanData span = _spans[i];
            double spanEndMs = span.DurationMs is > 0
                ? span.StartOffsetMs + span.DurationMs.Value
                : double.PositiveInfinity;

            if (sourceSessionMs < span.StartOffsetMs)
                continue;

            if (sourceSessionMs < spanEndMs || i == _spans.Count - 1)
                return span;
        }

        return _spans.Count > 0 ? _spans[^1] : null;
    }

    private void DisposeReader()
    {
        _reader?.Dispose();
        _reader = null;
        _cursor = null;
        _currentSpan = null;
    }

    public void Dispose()
        => DisposeReader();
}
