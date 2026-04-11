namespace ScreenStudio.Core.Encoding;

public interface IVideoEncoder : IDisposable
{
    /// <summary>
    /// Prepares the encoder for writing. Must be called before WriteFrame.
    /// </summary>
    void Initialize(string outputPath, int width, int height, int fps, int bitrateBps);

    /// <summary>
    /// Writes a single BGRA frame to the output.
    /// </summary>
    void WriteFrame(ScreenStudio.Core.Capture.FrameData frame);

    /// <summary>
    /// Flushes and finalizes the output file. Call after all WriteFrame calls are done.
    /// </summary>
    void FinalizeFile();
}
