namespace ScreenStudio.Core.Capture;

/// <summary>
/// Immutable frame data ready for encoding.
/// PtsHns = Presentation Timestamp in 100-nanosecond units (MF/ffmpeg PTS convention).
/// </summary>
public readonly record struct FrameData(
    byte[] Pixels,
    long PtsHns,
    int Width,
    int Height,
    int ByteCount)
{
    public FrameData(byte[] pixels, long ptsHns, int width, int height)
        : this(
            pixels,
            ptsHns,
            width,
            height,
            Math.Min(
                pixels?.Length ?? 0,
                checked(Math.Max(0, width) * Math.Max(0, height) * 4)))
    {
    }
}
