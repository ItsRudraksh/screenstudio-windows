using System.Diagnostics;
using ScreenStudio.Core.Capture;

namespace ScreenStudio.Core.Encoding;

/// <summary>
/// Encodes screen frames to H.264 MP4 by piping raw BGRA bytes to a bundled ffmpeg process.
/// This is the Phase 1 production encoder. Phase 2 can replace it with MediaFoundationEncoder
/// behind the same IVideoEncoder interface.
/// </summary>
public sealed class FFmpegEncoder : IVideoEncoder
{
    private Process? _ffmpegProcess;
    private Stream? _stdin;
    private int _width;
    private int _height;

    public void Initialize(string outputPath, int width, int height, int fps, int bitrateBps)
    {
        _width = width;
        _height = height;

        // Locate bundled ffmpeg (placed by the App project's build output)
        string ffmpegPath = Path.Combine(
            AppContext.BaseDirectory, "Assets", "ffmpeg", "ffmpeg.exe");

        if (!File.Exists(ffmpegPath))
            throw new FileNotFoundException(
                $"ffmpeg binary not found at expected path: {ffmpegPath}. " +
                "Ensure ffmpeg.exe is placed in Assets/ffmpeg/ and is set to 'Copy to Output Directory'.",
                ffmpegPath);

        // Build argument list
        string args = string.Join(" ",
            "-y",                                   // overwrite output without prompt
            "-f rawvideo",                          // input is raw pixel data
            "-pixel_format bgra",                   // BGRA matches WGC output format
            $"-video_size {width}x{height}",        // exact capture dimensions
            $"-framerate {fps}",                    // target frame rate declaration
            "-i pipe:0",                            // read from stdin (pipe:0)
            "-vf format=yuv420p",                   // convert to YUV420 for broad compat
            "-c:v libx264",                         // software H.264 encoder
            "-preset veryfast",                     // fast encode, good quality trade-off
            $"-b:v {bitrateBps}",                   // target bitrate (e.g. 20_000_000 = 20 Mbps)
            "-movflags +faststart",                 // moov atom at front for web streaming
            $"\"{outputPath}\""                     // output file path
        );

        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,   // capture ffmpeg log output
            CreateNoWindow = true,
        };

        _ffmpegProcess = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start ffmpeg process.");

        _stdin = _ffmpegProcess.StandardInput.BaseStream;

        // Drain ffmpeg stderr asynchronously — writes go to Debug output
        _ = Task.Run(async () =>
        {
            string? line;
            while ((line = await _ffmpegProcess.StandardError.ReadLineAsync()) != null)
                Debug.WriteLine($"[ffmpeg] {line}");
        });
    }

    public void WriteFrame(FrameData frame)
    {
        // frame.Pixels is row-contiguous BGRA — write directly to stdin
        _stdin!.Write(frame.Pixels, 0, frame.Pixels.Length);
    }

    public void FinalizeFile()
    {
        _stdin?.Flush();
        _stdin?.Close();    // closing stdin signals ffmpeg that input is done
        _ffmpegProcess?.WaitForExit(30_000);    // 30 second timeout
    }

    public void Dispose()
    {
        try { _stdin?.Dispose(); } catch { /* ignore — may already be closed */ }
        try { if (_ffmpegProcess?.HasExited == false) _ffmpegProcess?.Kill(); } catch { }
        _ffmpegProcess?.Dispose();
    }
}
