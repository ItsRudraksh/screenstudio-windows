using ScreenStudio.Core.Capture;

namespace ScreenStudio.Core.Encoding;

/// <summary>
/// DEBUG ONLY — dumps raw BGRA frames to a .bgra binary file for pixel-level inspection.
/// Not instantiated in production RecordingSession.
///
/// To inspect a dump:
///   ffmpeg -f rawvideo -pix_fmt bgra -s WxH -r 60 -i dump.bgra -frames:v 1 frame0.png
/// </summary>
public sealed class RawFrameEncoder : IVideoEncoder
{
    private FileStream? _stream;

    public void Initialize(string outputPath, int width, int height, int fps, int bitrateBps)
    {
        string path = Path.ChangeExtension(outputPath, ".bgra");
        _stream = File.Create(path);
    }

    public void WriteFrame(FrameData frame)
        => _stream!.Write(frame.Pixels, 0, frame.ByteCount);

    public void FinalizeFile()
        => _stream?.Flush();

    public void Dispose()
        => _stream?.Dispose();
}
