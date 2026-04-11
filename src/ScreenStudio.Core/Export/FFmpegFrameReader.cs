using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ScreenStudio.Core.Export;

/// <summary>
/// Decodes a video file frame-by-frame by piping ffmpeg's rawvideo output to stdout.
/// Symmetric with FFmpegEncoder: uses the same bundled ffmpeg binary.
/// </summary>
public sealed class FFmpegFrameReader : IDisposable
{
    private readonly Process _ffmpegProcess;
    private readonly Stream _stdout;
    private readonly int _frameSize;  // width × height × 4

    public int Width { get; }
    public int Height { get; }
    public int Fps { get; }

    /// <summary>Total frames decoded so far. Valid after the read loop finishes.</summary>
    public int TotalDecodedFrames { get; private set; }

    // NOTE: TotalFrames is NOT provided upfront — piped ffmpeg delivers frames until EOF.
    // The ExportPipeline computes expected frame count from SessionMetadata:
    //   expectedFrames = (int)(meta.DurationMs / 1000.0 * fps)
    // This is used for progress reporting only; the actual loop terminates on ReadFrame() == false.

    /// <summary>
    /// Starts an ffmpeg process that decodes the input video to raw BGRA on stdout.
    /// Stderr is drained asynchronously on Task.Run (same pattern as FFmpegEncoder).
    /// </summary>
    public FFmpegFrameReader(string videoPath, int width, int height, int fps)
    {
        Width = width;
        Height = height;
        Fps = fps;
        _frameSize = width * height * 4;

        string ffmpegPath = Path.Combine(
            AppContext.BaseDirectory, "Assets", "ffmpeg", "ffmpeg.exe");

        if (!File.Exists(ffmpegPath))
            throw new FileNotFoundException(
                $"ffmpeg binary not found at: {ffmpegPath}", ffmpegPath);

        // Decode video to raw BGRA on stdout, suppress metadata output
        string args = $"-i \"{videoPath}\" -f rawvideo -pix_fmt bgra -an -v quiet pipe:1";

        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        // Increase pipe buffer size for performance
        psi.StandardOutputEncoding = null;

        _ffmpegProcess = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start ffmpeg decode process.");

        _stdout = _ffmpegProcess.StandardOutput.BaseStream;

        // Drain stderr asynchronously — prevents deadlock if stderr fills up
        _ = Task.Run(async () =>
        {
            string? line;
            while ((line = await _ffmpegProcess.StandardError.ReadLineAsync()) != null)
                Debug.WriteLine($"[FFmpegFrameReader] {line}");
        });
    }

    /// <summary>
    /// Reads exactly one frame (width × height × 4 bytes) into the pre-allocated buffer.
    /// Returns false on EOF.
    /// </summary>
    public bool ReadFrame(byte[] buffer)
    {
        int totalRead = 0;
        while (totalRead < _frameSize)
        {
            int read = _stdout.Read(buffer, totalRead, _frameSize - totalRead);
            if (read == 0)
                return totalRead == 0 ? false : true; // EOF or partial last frame
            totalRead += read;
        }
        TotalDecodedFrames++;
        return true;
    }

    /// <summary>
    /// Returns the timestamp in milliseconds for the given frame index
    /// assuming constant frame rate.
    /// </summary>
    public double FrameTimestampMs(int frameIndex)
        => frameIndex * 1000.0 / Fps;

    /// <summary>
    /// Probes the actual duration of a video file by running ffmpeg -i and parsing
    /// the "Duration:" line from stderr. Returns 0 if probing fails.
    /// Used by ExportPipeline to detect recording drift and compute a stretch factor.
    /// </summary>
    public static double ProbeVideoDurationMs(string videoPath)
    {
        string ffmpegPath = Path.Combine(
            AppContext.BaseDirectory, "Assets", "ffmpeg", "ffmpeg.exe");

        if (!File.Exists(ffmpegPath)) return 0;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = $"-i \"{videoPath}\"",
                UseShellExecute = false,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };

            using var proc = Process.Start(psi);
            if (proc is null) return 0;

            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(5000);

            // Parse: "  Duration: 00:00:15.07, start: ..."
            var m = Regex.Match(stderr,
                @"Duration:\s*(\d+):(\d+):(\d+\.\d+)",
                RegexOptions.Singleline);

            if (!m.Success) return 0;

            double hours   = double.Parse(m.Groups[1].Value);
            double minutes = double.Parse(m.Groups[2].Value);
            double seconds = double.Parse(m.Groups[3].Value);
            return (hours * 3600 + minutes * 60 + seconds) * 1000.0;
        }
        catch
        {
            return 0;
        }
    }

    public void Dispose()
    {
        try { _stdout.Dispose(); } catch { }
        try { if (_ffmpegProcess?.HasExited == false) _ffmpegProcess?.Kill(); } catch { }
        _ffmpegProcess?.Dispose();
    }
}
