using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Export;

internal sealed class SegmentedPrimaryVideoCursor : IDisposable
{
    private readonly RecordingSessionData _session;
    private readonly int _width;
    private readonly int _height;
    private readonly int _fps;
    private readonly int _frameBufferSize;

    private FFmpegFrameReader? _reader;
    private SequentialFrameCursor? _cursor;
    private RecordingSessionSpanData? _currentSpan;
    private double _currentSpanStretchFactor = 1.0;

    public SegmentedPrimaryVideoCursor(RecordingSessionData session, int width, int height, int fps)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _width = width;
        _height = height;
        _fps = fps > 0 ? fps : 60;
        _frameBufferSize = width * height * 4;
    }

    public ReadOnlySpan<byte> GetFrame(double sourceSessionMs)
    {
        EnsureSpanLoaded(sourceSessionMs);
        if (_cursor is null || _currentSpan is null)
            throw new InvalidOperationException("No primary span is available for segmented playback.");

        double localTimelineMs = Math.Max(0, sourceSessionMs - _currentSpan.StartOffsetMs);
        double decodeMs = _currentSpanStretchFactor > 0
            ? localTimelineMs / _currentSpanStretchFactor
            : localTimelineMs;

        _cursor.AdvanceTo(decodeMs);
        return _cursor.CurrentFrame;
    }

    private void EnsureSpanLoaded(double sourceSessionMs)
    {
        RecordingSessionSpanData span = ResolveSpan(sourceSessionMs);
        if (ReferenceEquals(_currentSpan, span))
            return;

        DisposeReader();
        _reader = new FFmpegFrameReader(span.PrimaryVideoPath, _width, _height, _fps);
        _cursor = new SequentialFrameCursor(_reader, _frameBufferSize);
        if (!_cursor.HasFrame)
            throw new InvalidOperationException($"Primary span '{span.Id}' did not yield any frames.");

        double actualDurationMs = FFmpegFrameReader.ProbeVideoDurationMs(span.PrimaryVideoPath);
        double expectedDurationMs = span.DurationMs.GetValueOrDefault();
        _currentSpanStretchFactor = actualDurationMs > 0 && expectedDurationMs > 0
            ? expectedDurationMs / actualDurationMs
            : 1.0;
        _currentSpan = span;
    }

    private RecordingSessionSpanData ResolveSpan(double sourceSessionMs)
    {
        if (_session.Spans.Count == 0)
            throw new InvalidOperationException("Segmented primary playback requires runtime spans.");

        for (int i = 0; i < _session.Spans.Count; i++)
        {
            RecordingSessionSpanData span = _session.Spans[i];
            double spanEndMs = span.DurationMs is > 0
                ? span.StartOffsetMs + span.DurationMs.Value
                : double.PositiveInfinity;

            if (sourceSessionMs < span.StartOffsetMs)
                continue;

            if (sourceSessionMs < spanEndMs || i == _session.Spans.Count - 1)
                return span;
        }

        return _session.Spans[^1];
    }

    private void DisposeReader()
    {
        _reader?.Dispose();
        _reader = null;
        _cursor = null;
        _currentSpan = null;
        _currentSpanStretchFactor = 1.0;
    }

    public void Dispose()
        => DisposeReader();
}
