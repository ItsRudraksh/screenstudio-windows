using System.Diagnostics;
using System.Text.Json;

namespace ScreenStudio.Core.Session;

public sealed class SessionVideoImportService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _sessionRoot;
    private readonly Func<string, VideoImportProbeResult> _probeVideo;
    private readonly Func<DateTime> _utcNow;
    private readonly Func<DateTime> _localNow;

    public SessionVideoImportService(
        string sessionRoot,
        Func<string, VideoImportProbeResult>? probeVideo = null,
        Func<DateTime>? utcNow = null,
        Func<DateTime>? localNow = null)
    {
        if (string.IsNullOrWhiteSpace(sessionRoot))
            throw new ArgumentException("Session root is required.", nameof(sessionRoot));

        _sessionRoot = sessionRoot;
        _probeVideo = probeVideo ?? ProbeVideo;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _localNow = localNow ?? (() => DateTime.Now);
    }

    public static SessionVideoImportService CreateDefault()
        => new(SessionStoragePaths.GetDefaultSessionRoot());

    public string SessionRoot => _sessionRoot;

    public SessionVideoImportResult ImportVideo(string sourceVideoPath)
    {
        if (string.IsNullOrWhiteSpace(sourceVideoPath))
            throw new ArgumentException("Video path is required.", nameof(sourceVideoPath));

        string fullSourcePath = Path.GetFullPath(sourceVideoPath);
        if (!File.Exists(fullSourcePath))
            throw new FileNotFoundException("The selected video file does not exist.", fullSourcePath);

        using (File.Open(fullSourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
        }

        VideoImportProbeResult probe = _probeVideo(fullSourcePath);
        string extension = Path.GetExtension(fullSourcePath);
        if (string.IsNullOrWhiteSpace(extension))
            extension = ".mp4";

        Directory.CreateDirectory(_sessionRoot);

        string sessionDir = CreateUniqueSessionDirectoryPath();
        Directory.CreateDirectory(sessionDir);

        try
        {
            string relativePrimaryVideoPath = SessionStoragePaths.GetImportedPrimaryVideoRelativePath(extension);
            string importedVideoPath = Path.Combine(sessionDir, relativePrimaryVideoPath);
            string? importedVideoDir = Path.GetDirectoryName(importedVideoPath);
            if (!string.IsNullOrWhiteSpace(importedVideoDir))
                Directory.CreateDirectory(importedVideoDir);

            string tempImportedVideoPath = $"{importedVideoPath}.part";
            File.Copy(fullSourcePath, tempImportedVideoPath, overwrite: true);
            File.Move(tempImportedVideoPath, importedVideoPath, overwrite: true);

            var metadata = new SessionMetadata
            {
                Width = probe.Width,
                Height = probe.Height,
                TargetFps = probe.TargetFps,
                TotalFrames = probe.TotalFrames,
                DroppedFrames = 0,
                DurationMs = probe.DurationMs,
                StartTimeUtc = _utcNow(),
                SystemAudioStartOffsetTicks = 0,
                MicAudioStartOffsetTicks = 0,
                ClockFrequency = Stopwatch.Frequency,
                SystemAudioCaptured = false,
                MicAudioCaptured = false,
                ImportedPrimaryAudioAvailable = probe.HasEmbeddedAudio,
                KeyboardEventsCaptured = false,
                KeyboardTypingTelemetryCaptured = false,
                WebcamCaptured = false,
                WebcamWidth = 0,
                WebcamHeight = 0,
                WebcamFps = 0,
                WebcamStartOffsetTicks = 0,
            };

            WriteMetadata(sessionDir, metadata);

            var mediaSources = new SessionMediaSourcesDocument
            {
                Sources =
                [
                    SessionMediaSourceResolver.CreateSingleSegmentSource(
                        "imported-primary-video",
                        SessionMediaSourceResolver.ScreenRole,
                        SessionMediaSourceResolver.ImportedOrigin,
                        relativePrimaryVideoPath),
                ],
            };
            mediaSources.Save(sessionDir);
            SessionMediaSourceResolver.CreateCapabilityDocument(mediaSources).Save(sessionDir);

            return new SessionVideoImportResult(sessionDir, importedVideoPath, probe);
        }
        catch
        {
            try
            {
                if (Directory.Exists(sessionDir))
                    Directory.Delete(sessionDir, recursive: true);
            }
            catch
            {
            }

            throw;
        }
    }

    private string CreateUniqueSessionDirectoryPath()
    {
        string basePath = SessionStoragePaths.CreateTimestampedSessionDirectoryPath(_sessionRoot, _localNow());
        if (!Directory.Exists(basePath))
            return basePath;

        for (int suffix = 1; suffix < 1000; suffix++)
        {
            string candidate = $"{basePath}_import-{suffix:D2}";
            if (!Directory.Exists(candidate))
                return candidate;
        }

        throw new IOException("Could not allocate a unique imported session directory.");
    }

    private static void WriteMetadata(string sessionDir, SessionMetadata metadata)
    {
        string path = Path.Combine(sessionDir, SessionStoragePaths.SessionMetadataFileName);
        string tempPath = $"{path}.tmp";
        string json = JsonSerializer.Serialize(metadata, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
        });
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, path, overwrite: true);
    }

    private static VideoImportProbeResult ProbeVideo(string videoPath)
    {
        string ffprobePath = ResolveFfprobePath();
        var startInfo = new ProcessStartInfo
        {
            FileName = ffprobePath,
            Arguments = $"-v error -print_format json -show_streams -show_format \"{videoPath}\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start ffprobe.");

        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        if (process.ExitCode != 0)
            throw new InvalidDataException(string.IsNullOrWhiteSpace(stderr)
                ? "ffprobe could not read the selected video file."
                : $"ffprobe could not read the selected video file: {stderr.Trim()}");

        var payload = JsonSerializer.Deserialize<FfprobePayload>(stdout, JsonOptions)
            ?? throw new InvalidDataException("ffprobe returned an empty result.");

        FfprobeStream? primaryVideo = payload.Streams.FirstOrDefault(stream =>
            string.Equals(stream.CodecType, "video", StringComparison.OrdinalIgnoreCase));
        if (primaryVideo is null)
            throw new InvalidDataException("The selected file does not contain a video stream.");

        int width = primaryVideo.Width.GetValueOrDefault();
        int height = primaryVideo.Height.GetValueOrDefault();
        if (width <= 0 || height <= 0)
            throw new InvalidDataException("The selected file reported an invalid video size.");

        double durationMs = TryParseSeconds(primaryVideo.Duration)
            ?? TryParseSeconds(payload.Format?.Duration)
            ?? 0;
        durationMs *= 1000.0;
        if (durationMs <= 0)
            throw new InvalidDataException("The selected file reported an invalid duration.");

        double fps = ParseFrameRate(primaryVideo.AvgFrameRate)
            ?? ParseFrameRate(primaryVideo.RFrameRate)
            ?? 30.0;
        int targetFps = Math.Max(1, (int)Math.Round(fps));
        int totalFrames = primaryVideo.NbFrames is not null && int.TryParse(primaryVideo.NbFrames, out int parsedFrames) && parsedFrames > 0
            ? parsedFrames
            : Math.Max(1, (int)Math.Round((durationMs / 1000.0) * targetFps));

        bool hasEmbeddedAudio = payload.Streams.Any(stream =>
            string.Equals(stream.CodecType, "audio", StringComparison.OrdinalIgnoreCase));

        return new VideoImportProbeResult(width, height, targetFps, totalFrames, durationMs, hasEmbeddedAudio);
    }

    private static string ResolveFfprobePath()
    {
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "Assets", "ffmpeg", "ffprobe.exe"),
            Path.Combine(AppContext.BaseDirectory, "ffprobe.exe"),
        ];

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
                return candidate;
        }

        return "ffprobe";
    }

    private static double? ParseFrameRate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        string[] parts = value.Split('/');
        if (parts.Length == 2
            && double.TryParse(parts[0], out double numerator)
            && double.TryParse(parts[1], out double denominator)
            && denominator > 0)
        {
            return numerator / denominator;
        }

        return double.TryParse(value, out double directValue) && directValue > 0
            ? directValue
            : null;
    }

    private static double? TryParseSeconds(string? value)
        => double.TryParse(value, out double seconds) && seconds > 0
            ? seconds
            : null;

    private sealed class FfprobePayload
    {
        public FfprobeStream[] Streams { get; init; } = [];

        public FfprobeFormat? Format { get; init; }
    }

    private sealed class FfprobeStream
    {
        public string? CodecType { get; init; }

        public int? Width { get; init; }

        public int? Height { get; init; }

        public string? Duration { get; init; }

        public string? AvgFrameRate { get; init; }

        public string? RFrameRate { get; init; }

        public string? NbFrames { get; init; }
    }

    private sealed class FfprobeFormat
    {
        public string? Duration { get; init; }
    }
}

public sealed record SessionVideoImportResult(
    string SessionDirectory,
    string ImportedVideoPath,
    VideoImportProbeResult Probe);

public sealed record VideoImportProbeResult(
    int Width,
    int Height,
    int TargetFps,
    int TotalFrames,
    double DurationMs,
    bool HasEmbeddedAudio);
