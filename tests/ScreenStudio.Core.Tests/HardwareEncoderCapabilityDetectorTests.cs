using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Tests;

public class HardwareEncoderCapabilityDetectorTests
{
    [Fact]
    public void ParseEncoderNames_FindsHardwareH264Encoders()
    {
        string output = """
            Encoders:
             V....D h264_nvenc           NVIDIA NVENC H.264 encoder
             V....D h264_amf             AMD AMF H.264 Encoder
             V....D h264_qsv             H.264 / AVC / MPEG-4 AVC / MPEG-4 part 10 (Intel Quick Sync Video acceleration)
            """;

        var encoders = HardwareEncoderCapabilityDetector.ParseEncoderNames(output);

        Assert.Contains("h264_nvenc", encoders);
        Assert.Contains("h264_amf", encoders);
        Assert.Contains("h264_qsv", encoders);
    }

    [Fact]
    public void BuildProbeOrder_PrefersDetectedVendorBeforeFallbackOrder()
    {
        var adapters = new[]
        {
            new GraphicsAdapterInfo("Intel UHD", 0x8086, IsSoftware: false, GraphicsAdapterVendor.Intel),
        };

        var order = HardwareEncoderCapabilityDetector.BuildProbeOrder(adapters);

        Assert.Equal(ExportVideoEncoderKind.H264Qsv, order[0]);
        Assert.Equal(ExportVideoEncoderKind.H264Nvenc, order[1]);
        Assert.Equal(ExportVideoEncoderKind.H264Amf, order[2]);
    }

    [Fact]
    public void SelectEncoderKind_UsesDeterministicPriorityAcrossSuccessfulProbes()
    {
        var probeResults = new[]
        {
            new HardwareEncoderProbeResult(
                ExportVideoEncoderKind.H264Amf,
                "h264_amf",
                Listed: true,
                ProbeAttempted: true,
                ProbeSucceeded: true,
                ExitCode: 0,
                FailureReason: null,
                StderrSnippet: null),
            new HardwareEncoderProbeResult(
                ExportVideoEncoderKind.H264Nvenc,
                "h264_nvenc",
                Listed: true,
                ProbeAttempted: true,
                ProbeSucceeded: true,
                ExitCode: 0,
                FailureReason: null,
                StderrSnippet: null),
            new HardwareEncoderProbeResult(
                ExportVideoEncoderKind.H264Qsv,
                "h264_qsv",
                Listed: true,
                ProbeAttempted: true,
                ProbeSucceeded: false,
                ExitCode: 1,
                FailureReason: "failed",
                StderrSnippet: "failed"),
        };

        var selected = HardwareEncoderCapabilityDetector.SelectEncoderKind(probeResults);

        Assert.Equal(ExportVideoEncoderKind.H264Nvenc, selected);
    }

    [Theory]
    [InlineData(ExportVideoEncoderKind.H264Nvenc, "256x256", "-vf format=nv12", "-c:v h264_nvenc")]
    [InlineData(ExportVideoEncoderKind.H264Amf, "256x256", "-vf format=nv12", "-c:v h264_amf")]
    [InlineData(ExportVideoEncoderKind.H264Qsv, "256x256", "-vf format=nv12,hwupload=extra_hw_frames=4", "-c:v h264_qsv")]
    public void BuildDryRunArguments_UsesCompatibilitySafeProbeInputs(
        ExportVideoEncoderKind encoderKind,
        string expectedResolution,
        string expectedFilter,
        string expectedCodecArgument)
    {
        string args = HardwareEncoderCapabilityDetector.BuildDryRunArguments(encoderKind);

        Assert.Contains(expectedResolution, args, StringComparison.Ordinal);
        Assert.Contains(expectedFilter, args, StringComparison.Ordinal);
        Assert.Contains(expectedCodecArgument, args, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DetectAsync_FallsBackToSoftwareWhenFfmpegBinaryMissing()
    {
        var detector = CreateDetector(
            adapters: Array.Empty<GraphicsAdapterInfo>(),
            ffmpegRunner: (_, _, _, _) => throw new InvalidOperationException("runner should not be used"),
            ffmpegExists: false);

        var snapshot = await detector.DetectAsync();

        Assert.False(snapshot.HardwareAvailable);
        Assert.Equal(ExportVideoEncoderKind.SoftwareX264, snapshot.SelectedEncoderKind);
        Assert.All(snapshot.ProbeResults, result => Assert.False(result.ProbeSucceeded));
    }

    [Fact]
    public async Task DetectAsync_SelectsSoftwareWhenMatchingVendorProbeFails()
    {
        var adapters = new[]
        {
            new GraphicsAdapterInfo("NVIDIA RTX", 0x10DE, IsSoftware: false, GraphicsAdapterVendor.Nvidia),
        };

        var detector = CreateDetector(
            adapters,
            (path, args, timeout, ct) => Task.FromResult(args.Contains("-encoders", StringComparison.Ordinal)
                ? SuccessResult("""
                    Encoders:
                     V....D h264_nvenc
                    """)
                : FailureResult("nvenc init failed", exitCode: 1)),
            ffmpegExists: true);

        var snapshot = await detector.DetectAsync();

        Assert.False(snapshot.HardwareAvailable);
        Assert.Equal(ExportVideoEncoderKind.SoftwareX264, snapshot.SelectedEncoderKind);
        var nvenc = Assert.Single(snapshot.ProbeResults, result => result.EncoderKind == ExportVideoEncoderKind.H264Nvenc);
        Assert.True(nvenc.Listed);
        Assert.True(nvenc.ProbeAttempted);
        Assert.False(nvenc.ProbeSucceeded);
    }

    [Fact]
    public async Task DetectAsync_SelectsAmfWhenAmdProbeSucceeds()
    {
        var adapters = new[]
        {
            new GraphicsAdapterInfo("AMD Radeon", 0x1002, IsSoftware: false, GraphicsAdapterVendor.Amd),
        };

        var detector = CreateDetector(
            adapters,
            (path, args, timeout, ct) => Task.FromResult(args.Contains("-encoders", StringComparison.Ordinal)
                ? SuccessResult("""
                    Encoders:
                     V....D h264_amf
                    """)
                : args.Contains("h264_amf", StringComparison.Ordinal)
                    ? SuccessResult(string.Empty)
                    : FailureResult("unexpected probe", 1)),
            ffmpegExists: true);

        var snapshot = await detector.DetectAsync();

        Assert.True(snapshot.HardwareAvailable);
        Assert.Equal(ExportVideoEncoderKind.H264Amf, snapshot.SelectedEncoderKind);
    }

    [Fact]
    public async Task DetectAsync_PrefersNvencWhenMultipleHardwareProbesSucceed()
    {
        var adapters = new[]
        {
            new GraphicsAdapterInfo("Intel UHD", 0x8086, IsSoftware: false, GraphicsAdapterVendor.Intel),
            new GraphicsAdapterInfo("NVIDIA RTX", 0x10DE, IsSoftware: false, GraphicsAdapterVendor.Nvidia),
        };

        var detector = CreateDetector(
            adapters,
            (path, args, timeout, ct) => Task.FromResult(args.Contains("-encoders", StringComparison.Ordinal)
                ? SuccessResult("""
                    Encoders:
                     V....D h264_nvenc
                     V....D h264_qsv
                    """)
                : args.Contains("h264_nvenc", StringComparison.Ordinal) || args.Contains("h264_qsv", StringComparison.Ordinal)
                    ? SuccessResult(string.Empty)
                    : FailureResult("unexpected probe", 1)),
            ffmpegExists: true);

        var snapshot = await detector.DetectAsync();

        Assert.True(snapshot.HardwareAvailable);
        Assert.Equal(ExportVideoEncoderKind.H264Nvenc, snapshot.SelectedEncoderKind);
    }

    [Fact]
    public async Task PrepareExecutionPlanAsync_UsesDetectorResultInReturnedEncoderPlan()
    {
        var detector = CreateDetector(
            adapters: Array.Empty<GraphicsAdapterInfo>(),
            ffmpegRunner: (path, args, timeout, ct) => Task.FromResult(args.Contains("-encoders", StringComparison.Ordinal)
                ? SuccessResult(string.Empty)
                : FailureResult("unexpected probe", 1)),
            ffmpegExists: true);

        var settings = new ExportSettings();
        var plan = await ExportPipeline.PrepareExecutionPlanAsync(
            settings,
            sourceFps: 60,
            sourceWidth: 1920,
            sourceHeight: 1080,
            detector);

        Assert.Equal(ExportVideoEncoderKind.SoftwareX264, plan.EncoderPlan.SelectedEncoderKind);
        Assert.False(plan.EncoderPlan.HardwareAvailable);
        Assert.Equal(plan.EncoderPlan.SelectedEncoderKind, plan.EncoderPlan.CapabilitySnapshot.SelectedEncoderKind);
        Assert.Equal("libx264", plan.EncoderPlan.FfmpegCodecName);
        Assert.Equal("software H.264 encoder", plan.EncoderPlan.StatusLabel);
        Assert.False(plan.EncoderPlan.AllowsSoftwareFallback);
        Assert.Equal(60, plan.RenderPlan.RenderFps);
    }

    private static HardwareEncoderCapabilityDetector CreateDetector(
        IReadOnlyList<GraphicsAdapterInfo> adapters,
        Func<string, string, TimeSpan, CancellationToken, Task<HardwareEncoderCapabilityDetector.FfmpegProcessResult>> ffmpegRunner,
        bool ffmpegExists)
    {
        return new HardwareEncoderCapabilityDetector(
            () => adapters,
            ffmpegRunner,
            () => @"C:\fake\ffmpeg.exe",
            _ => ffmpegExists);
    }

    private static HardwareEncoderCapabilityDetector.FfmpegProcessResult SuccessResult(string output) =>
        new(0, output, string.Empty, TimedOut: false);

    private static HardwareEncoderCapabilityDetector.FfmpegProcessResult FailureResult(string stderr, int exitCode) =>
        new(exitCode, string.Empty, stderr, TimedOut: false);
}
