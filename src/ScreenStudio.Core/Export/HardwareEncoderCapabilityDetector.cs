using System.Diagnostics;
using System.Text;

namespace ScreenStudio.Core.Export;

public sealed class HardwareEncoderCapabilityDetector
{
    private static readonly ExportVideoEncoderKind[] HardwareEncoderPriority =
    [
        ExportVideoEncoderKind.H264Nvenc,
        ExportVideoEncoderKind.H264Amf,
        ExportVideoEncoderKind.H264Qsv,
    ];

    private static readonly IReadOnlyDictionary<ExportVideoEncoderKind, string> EncoderNames =
        new Dictionary<ExportVideoEncoderKind, string>
        {
            [ExportVideoEncoderKind.H264Nvenc] = "h264_nvenc",
            [ExportVideoEncoderKind.H264Amf] = "h264_amf",
            [ExportVideoEncoderKind.H264Qsv] = "h264_qsv",
            [ExportVideoEncoderKind.SoftwareX264] = "libx264",
        };

    private readonly Func<IReadOnlyList<GraphicsAdapterInfo>> _adapterInventoryProvider;
    private readonly Func<string, string, TimeSpan, CancellationToken, Task<FfmpegProcessResult>> _ffmpegRunner;
    private readonly Func<string> _ffmpegPathResolver;
    private readonly Func<string, bool> _fileExists;

    public HardwareEncoderCapabilityDetector()
        : this(
            GraphicsAdapterInventory.GetAvailableAdapters,
            RunFfmpegAsync,
            ExportPipeline.ResolveFfmpegPath,
            File.Exists)
    {
    }

    internal HardwareEncoderCapabilityDetector(
        Func<IReadOnlyList<GraphicsAdapterInfo>> adapterInventoryProvider,
        Func<string, string, TimeSpan, CancellationToken, Task<FfmpegProcessResult>> ffmpegRunner,
        Func<string> ffmpegPathResolver,
        Func<string, bool> fileExists)
    {
        _adapterInventoryProvider = adapterInventoryProvider ?? throw new ArgumentNullException(nameof(adapterInventoryProvider));
        _ffmpegRunner = ffmpegRunner ?? throw new ArgumentNullException(nameof(ffmpegRunner));
        _ffmpegPathResolver = ffmpegPathResolver ?? throw new ArgumentNullException(nameof(ffmpegPathResolver));
        _fileExists = fileExists ?? throw new ArgumentNullException(nameof(fileExists));
    }

    public async Task<HardwareEncoderCapabilitySnapshot> DetectAsync(CancellationToken ct = default)
    {
        IReadOnlyList<GraphicsAdapterInfo> adapters;
        try
        {
            adapters = _adapterInventoryProvider();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[HardwareEncoderCapabilityDetector] Adapter inventory failed: {ex}");
            adapters = Array.Empty<GraphicsAdapterInfo>();
        }

        string ffmpegPath = _ffmpegPathResolver();
        if (!_fileExists(ffmpegPath))
        {
            return CreateFallbackSnapshot(
                adapters,
                "Bundled ffmpeg executable was not found.");
        }

        FfmpegProcessResult encoderListResult;
        try
        {
            encoderListResult = await _ffmpegRunner(
                ffmpegPath,
                "-hide_banner -encoders",
                TimeSpan.FromSeconds(5),
                ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[HardwareEncoderCapabilityDetector] ffmpeg encoder enumeration failed: {ex}");
            return CreateFallbackSnapshot(
                adapters,
                $"Failed to query ffmpeg encoders: {ex.Message}");
        }

        if (encoderListResult.TimedOut)
        {
            return CreateFallbackSnapshot(
                adapters,
                "ffmpeg encoder enumeration timed out.");
        }

        var listedEncoders = ParseEncoderNames(encoderListResult.CombinedOutput);
        var probeOrder = BuildProbeOrder(adapters);
        var probeResults = new Dictionary<ExportVideoEncoderKind, HardwareEncoderProbeResult>();

        foreach (var encoderKind in HardwareEncoderPriority)
        {
            bool listed = listedEncoders.Contains(GetEncoderName(encoderKind));
            probeResults[encoderKind] = new HardwareEncoderProbeResult(
                encoderKind,
                GetEncoderName(encoderKind),
                listed,
                ProbeAttempted: false,
                ProbeSucceeded: false,
                ExitCode: encoderListResult.ExitCode,
                FailureReason: listed ? null : "Encoder not listed by ffmpeg -encoders.",
                StderrSnippet: listed ? null : BoundSnippet(encoderListResult.CombinedOutput));
        }

        foreach (var encoderKind in probeOrder)
        {
            var current = probeResults[encoderKind];
            if (!current.Listed)
                continue;

            var probeArgs = BuildDryRunArguments(encoderKind);
            FfmpegProcessResult probeResult;

            try
            {
                probeResult = await _ffmpegRunner(
                    ffmpegPath,
                    probeArgs,
                    TimeSpan.FromSeconds(10),
                    ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                probeResults[encoderKind] = current with
                {
                    ProbeAttempted = true,
                    ProbeSucceeded = false,
                    FailureReason = $"Probe failed to start: {ex.Message}",
                    StderrSnippet = BoundSnippet(ex.ToString()),
                };
                continue;
            }

            probeResults[encoderKind] = current with
            {
                ProbeAttempted = true,
                ProbeSucceeded = !probeResult.TimedOut && probeResult.ExitCode == 0,
                ExitCode = probeResult.ExitCode,
                FailureReason = probeResult.TimedOut
                    ? "Probe timed out."
                    : probeResult.ExitCode == 0
                        ? null
                        : $"ffmpeg probe exited with code {probeResult.ExitCode}.",
                StderrSnippet = BoundSnippet(probeResult.CombinedOutput),
            };
        }

        var orderedResults = HardwareEncoderPriority
            .Select(kind => probeResults[kind])
            .ToArray();

        var selectedEncoder = SelectEncoderKind(orderedResults);
        return new HardwareEncoderCapabilitySnapshot(
            adapters,
            orderedResults,
            selectedEncoder,
            selectedEncoder != ExportVideoEncoderKind.SoftwareX264);
    }

    internal static IReadOnlyList<ExportVideoEncoderKind> BuildProbeOrder(
        IReadOnlyList<GraphicsAdapterInfo> adapters)
    {
        var ordered = new List<ExportVideoEncoderKind>(HardwareEncoderPriority.Length);
        var seen = new HashSet<ExportVideoEncoderKind>();

        foreach (var vendor in adapters.Select(a => a.Vendor).Distinct())
        {
            var encoderKind = vendor switch
            {
                GraphicsAdapterVendor.Nvidia => ExportVideoEncoderKind.H264Nvenc,
                GraphicsAdapterVendor.Amd => ExportVideoEncoderKind.H264Amf,
                GraphicsAdapterVendor.Intel => ExportVideoEncoderKind.H264Qsv,
                _ => ExportVideoEncoderKind.SoftwareX264,
            };

            if (encoderKind != ExportVideoEncoderKind.SoftwareX264 && seen.Add(encoderKind))
                ordered.Add(encoderKind);
        }

        foreach (var encoderKind in HardwareEncoderPriority)
        {
            if (seen.Add(encoderKind))
                ordered.Add(encoderKind);
        }

        return ordered;
    }

    internal static HashSet<string> ParseEncoderNames(string output)
    {
        var encoders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using var reader = new StringReader(output ?? string.Empty);
        while (reader.ReadLine() is { } line)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('-'))
                continue;

            if (trimmed.StartsWith('V') || trimmed.StartsWith('A') || trimmed.StartsWith('S'))
            {
                var tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length >= 2)
                    encoders.Add(tokens[1]);
            }
        }

        return encoders;
    }

    internal static ExportVideoEncoderKind SelectEncoderKind(
        IReadOnlyList<HardwareEncoderProbeResult> probeResults)
    {
        foreach (var encoderKind in HardwareEncoderPriority)
        {
            var match = probeResults.FirstOrDefault(result => result.EncoderKind == encoderKind);
            if (match?.ProbeSucceeded == true)
                return encoderKind;
        }

        return ExportVideoEncoderKind.SoftwareX264;
    }

    internal static string GetEncoderName(ExportVideoEncoderKind encoderKind) =>
        EncoderNames[encoderKind];

    internal static string BuildDryRunArguments(ExportVideoEncoderKind encoderKind)
    {
        string encoderName = GetEncoderName(encoderKind);

        return encoderKind switch
        {
            ExportVideoEncoderKind.H264Qsv =>
                "-hide_banner -loglevel error -init_hw_device qsv=hw -filter_hw_device hw " +
                "-f lavfi -i color=c=black:s=256x256:r=1:d=1 " +
                "-frames:v 1 -an -vf format=nv12,hwupload=extra_hw_frames=4 " +
                $"-c:v {encoderName} -f null -",

            ExportVideoEncoderKind.H264Nvenc =>
                "-hide_banner -loglevel error " +
                "-f lavfi -i color=c=black:s=256x256:r=1:d=1 " +
                $"-frames:v 1 -an -vf format=nv12 -c:v {encoderName} -f null -",

            ExportVideoEncoderKind.H264Amf =>
                "-hide_banner -loglevel error " +
                "-f lavfi -i color=c=black:s=256x256:r=1:d=1 " +
                $"-frames:v 1 -an -vf format=nv12 -c:v {encoderName} -f null -",

            _ => throw new ArgumentOutOfRangeException(nameof(encoderKind), encoderKind, "Dry-run probes are only defined for hardware encoders."),
        };
    }

    private static HardwareEncoderCapabilitySnapshot CreateFallbackSnapshot(
        IReadOnlyList<GraphicsAdapterInfo> adapters,
        string reason)
    {
        var results = HardwareEncoderPriority
            .Select(kind => new HardwareEncoderProbeResult(
                kind,
                GetEncoderName(kind),
                Listed: false,
                ProbeAttempted: false,
                ProbeSucceeded: false,
                ExitCode: null,
                FailureReason: reason,
                StderrSnippet: null))
            .ToArray();

        return new HardwareEncoderCapabilitySnapshot(
            adapters,
            results,
            ExportVideoEncoderKind.SoftwareX264,
            HardwareAvailable: false);
    }

    private static string? BoundSnippet(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        const int maxLength = 400;
        var normalized = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return normalized.Length <= maxLength
            ? normalized
            : normalized[..maxLength];
    }

    private static async Task<FfmpegProcessResult> RunFfmpegAsync(
        string ffmpegPath,
        string args,
        TimeSpan timeout,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start ffmpeg process.");

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        bool timedOut = false;
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            timedOut = true;
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Ignore kill failures; the probe still resolves as a timeout.
            }
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        return new FfmpegProcessResult(
            timedOut ? -1 : process.ExitCode,
            stdout,
            stderr,
            timedOut);
    }

    internal sealed record FfmpegProcessResult(
        int ExitCode,
        string StdOut,
        string StdErr,
        bool TimedOut)
    {
        public string CombinedOutput
        {
            get
            {
                var builder = new StringBuilder();
                if (!string.IsNullOrWhiteSpace(StdOut))
                    builder.AppendLine(StdOut);
                if (!string.IsNullOrWhiteSpace(StdErr))
                    builder.AppendLine(StdErr);
                return builder.ToString();
            }
        }
    }
}
