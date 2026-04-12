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
    private bool _throwOnNonZeroExit;

    public void Initialize(string outputPath, int width, int height, int fps, int bitrateBps)
    {
        InitializeInternal(
            outputPath,
            width,
            height,
            fps,
            bitrateBps,
            encoderSettings: null,
            throwOnNonZeroExit: false);
    }

    public void Initialize(
        string outputPath,
        int width,
        int height,
        int fps,
        int bitrateBps,
        FFmpegVideoEncoderSettings encoderSettings)
    {
        ArgumentNullException.ThrowIfNull(encoderSettings);

        InitializeInternal(
            outputPath,
            width,
            height,
            fps,
            bitrateBps,
            encoderSettings,
            throwOnNonZeroExit: true);
    }

    private void InitializeInternal(
        string outputPath,
        int width,
        int height,
        int fps,
        int bitrateBps,
        FFmpegVideoEncoderSettings? encoderSettings,
        bool throwOnNonZeroExit)
    {
        _width = width;
        _height = height;
        _throwOnNonZeroExit = throwOnNonZeroExit;

        // Locate bundled ffmpeg (placed by the App project's build output)
        string ffmpegPath = Path.Combine(
            AppContext.BaseDirectory, "Assets", "ffmpeg", "ffmpeg.exe");

        if (!File.Exists(ffmpegPath))
            throw new FileNotFoundException(
                $"ffmpeg binary not found at expected path: {ffmpegPath}. " +
                "Ensure ffmpeg.exe is placed in Assets/ffmpeg/ and is set to 'Copy to Output Directory'.",
                ffmpegPath);

        string args = BuildArguments(outputPath, width, height, fps, bitrateBps, encoderSettings);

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

    internal static string BuildArguments(
        string outputPath,
        int width,
        int height,
        int fps,
        int bitrateBps,
        FFmpegVideoEncoderSettings? encoderSettings)
    {
        var encoderArguments = BuildVideoFilterAndCodecArguments(encoderSettings);
        return string.Join(" ",
            "-y",
            "-f rawvideo",
            "-pixel_format bgra",
            $"-video_size {width}x{height}",
            $"-framerate {fps}",
            "-i pipe:0",
            encoderArguments,
            $"-b:v {bitrateBps}",
            "-movflags +faststart",
            $"\"{outputPath}\"");
    }

    internal static string BuildVideoFilterAndCodecArguments(FFmpegVideoEncoderSettings? encoderSettings)
    {
        string codecName = encoderSettings?.CodecName ?? "libx264";

        return codecName switch
        {
            "h264_nvenc" => "-vf format=nv12 -c:v h264_nvenc",
            "h264_amf" => "-vf format=nv12 -c:v h264_amf",
            "h264_qsv" => "-vf format=nv12,hwupload=extra_hw_frames=64 -c:v h264_qsv",
            _ => "-vf format=yuv420p -c:v libx264 -preset veryfast",
        };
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

        if (_throwOnNonZeroExit && _ffmpegProcess is not null && _ffmpegProcess.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"ffmpeg exited with code {_ffmpegProcess.ExitCode} during export encoding.");
        }
    }

    public void Dispose()
    {
        try { _stdin?.Dispose(); } catch { /* ignore — may already be closed */ }
        try { if (_ffmpegProcess?.HasExited == false) _ffmpegProcess?.Kill(); } catch { }
        _ffmpegProcess?.Dispose();
    }
}
