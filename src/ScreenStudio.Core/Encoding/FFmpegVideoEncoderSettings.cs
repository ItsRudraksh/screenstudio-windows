namespace ScreenStudio.Core.Encoding;

public sealed record FFmpegVideoEncoderSettings(
    string CodecName,
    string StatusLabel,
    bool UsesHardware)
{
    public static FFmpegVideoEncoderSettings SoftwareX264 { get; } =
        new("libx264", "software H.264 encoder", UsesHardware: false);
}
