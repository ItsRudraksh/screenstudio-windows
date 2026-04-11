namespace ScreenStudio.Core.Capture;

/// <summary>
/// Immutable frame data ready for encoding.
/// PtsHns = Presentation Timestamp in 100-nanosecond units (MF/ffmpeg PTS convention).
/// </summary>
public readonly record struct FrameData(
    byte[] Pixels,
    long PtsHns,
    int Width,
    int Height);
