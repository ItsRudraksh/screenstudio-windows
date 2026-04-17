namespace ScreenStudio.Core.Export;

public enum GraphicsAdapterVendor
{
    Unknown,
    Nvidia,
    Amd,
    Intel,
}

public enum ExportVideoEncoderKind
{
    SoftwareX264,
    H264Nvenc,
    H264Amf,
    H264Qsv,
}

public sealed record GraphicsAdapterInfo(
    string Description,
    int VendorId,
    bool IsSoftware,
    GraphicsAdapterVendor Vendor);

public sealed record HardwareEncoderProbeResult(
    ExportVideoEncoderKind EncoderKind,
    string EncoderName,
    bool Listed,
    bool ProbeAttempted,
    bool ProbeSucceeded,
    int? ExitCode,
    string? FailureReason,
    string? StderrSnippet);

public sealed record HardwareEncoderCapabilitySnapshot(
    IReadOnlyList<GraphicsAdapterInfo> Adapters,
    IReadOnlyList<HardwareEncoderProbeResult> ProbeResults,
    ExportVideoEncoderKind SelectedEncoderKind,
    bool HardwareAvailable);

public sealed record ExportEncoderPlan(
    ExportVideoEncoderKind SelectedEncoderKind,
    bool HardwareAvailable,
    HardwareEncoderCapabilitySnapshot CapabilitySnapshot)
{
    public bool UsesHardware => HardwareAvailable;

    public bool AllowsSoftwareFallback => UsesHardware;

    public string FfmpegCodecName => SelectedEncoderKind switch
    {
        ExportVideoEncoderKind.H264Nvenc => "h264_nvenc",
        ExportVideoEncoderKind.H264Amf => "h264_amf",
        ExportVideoEncoderKind.H264Qsv => "h264_qsv",
        _ => "libx264",
    };

    public string StatusLabel => SelectedEncoderKind switch
    {
        ExportVideoEncoderKind.H264Nvenc => "NVIDIA hardware encoder",
        ExportVideoEncoderKind.H264Amf => "AMD hardware encoder",
        ExportVideoEncoderKind.H264Qsv => "Intel Quick Sync hardware encoder",
        _ => "software H.264 encoder",
    };
}

public sealed record ExportStatusUpdate(
    string Message,
    string ActiveEncoderLabel,
    ExportPipelineStage Stage = ExportPipelineStage.Setup,
    int AttemptIndex = 1,
    double? OverallProgress = null,
    int? TotalFrames = null,
    int? DecodedFrames = null,
    int? CompositedFrames = null,
    int? EncodedFrames = null,
    bool UsedSoftwareFallback = false);

internal sealed record ExportExecutionPlan(
    ExportRenderPlan RenderPlan,
    ExportEncoderPlan EncoderPlan);
