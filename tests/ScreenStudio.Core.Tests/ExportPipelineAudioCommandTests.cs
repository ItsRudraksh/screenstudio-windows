using ScreenStudio.Core.Export;

namespace ScreenStudio.Core.Tests;

public sealed class ExportPipelineAudioCommandTests
{
    [Fact]
    public void BuildMuxArguments_LoopingTrack_AddsStreamLoopBeforeInput()
    {
        var plan = new AudioExportPlan(
            [
                new AudioExportInput(
                    @"C:\music.wav",
                    0,
                    1.0,
                    "bgm",
                    AudioExportInputRole.BackgroundMusic,
                    AudioInputTimingMode.EditedTimelineLooping,
                    LoopEnabled: true),
            ],
            "[1:a]atrim=start=0:end=5,asetpts=PTS-STARTPTS[bgm_out];[bgm_out]volume=1[bgm_gain]",
            "bgm_gain",
            true);

        string args = ExportPipeline.BuildMuxArguments(@"C:\video.mp4", @"C:\out.mp4", plan);

        Assert.Contains("-stream_loop -1 -i \"C:\\music.wav\"", args);
        Assert.Contains("-map 0:v -map \"[bgm_gain]\"", args);
    }

    [Fact]
    public void BuildMuxArguments_NoAudio_UsesVideoCopyOnly()
    {
        var plan = new AudioExportPlan(Array.Empty<AudioExportInput>(), string.Empty, string.Empty, false);

        string args = ExportPipeline.BuildMuxArguments(@"C:\video.mp4", @"C:\out.mp4", plan);

        Assert.Equal("-y -i \"C:\\video.mp4\" -c:v copy \"C:\\out.mp4\"", args);
    }
}
