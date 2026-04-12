using ScreenStudio.Core.Encoding;

namespace ScreenStudio.Core.Tests;

public class FFmpegEncoderTests
{
    [Fact]
    public void BuildArguments_UsesSoftwareDefaultsWhenExportSettingsAreNotProvided()
    {
        string args = FFmpegEncoder.BuildArguments(
            @"C:\temp\out.mp4",
            width: 1920,
            height: 1080,
            fps: 60,
            bitrateBps: 20_000_000,
            encoderSettings: null);

        Assert.Contains("-vf format=yuv420p", args, StringComparison.Ordinal);
        Assert.Contains("-c:v libx264", args, StringComparison.Ordinal);
        Assert.Contains("-preset veryfast", args, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("h264_nvenc", "-vf format=nv12", "-c:v h264_nvenc")]
    [InlineData("h264_amf", "-vf format=nv12", "-c:v h264_amf")]
    [InlineData("h264_qsv", "-vf format=nv12,hwupload=extra_hw_frames=64", "-c:v h264_qsv")]
    public void BuildArguments_UsesExpectedHardwareCodecArguments(
        string codecName,
        string expectedFilter,
        string expectedCodecArgument)
    {
        var settings = new FFmpegVideoEncoderSettings(codecName, "hardware encoder", UsesHardware: true);

        string args = FFmpegEncoder.BuildArguments(
            @"C:\temp\out.mp4",
            width: 1920,
            height: 1080,
            fps: 60,
            bitrateBps: 20_000_000,
            encoderSettings: settings);

        Assert.Contains(expectedFilter, args, StringComparison.Ordinal);
        Assert.Contains(expectedCodecArgument, args, StringComparison.Ordinal);
        Assert.DoesNotContain("-preset veryfast", args, StringComparison.Ordinal);
    }
}
