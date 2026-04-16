using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Export;

namespace ScreenStudio.Core.Tests;

public sealed class PreviewAudioAndWaveformTests
{
    [Fact]
    public void BuildAudioRenderArguments_ProducesAudioOnlyPreviewMixCommand()
    {
        var plan = new AudioExportPlan(
            [
                new AudioExportInput(
                    @"C:\capture.mp4",
                    0,
                    1.0,
                    "src",
                    AudioExportInputRole.ImportedPrimaryAudio,
                    AudioInputTimingMode.SourceTimeline),
                new AudioExportInput(
                    @"C:\music.wav",
                    0,
                    0.6,
                    "bgm",
                    AudioExportInputRole.BackgroundMusic,
                    AudioInputTimingMode.EditedTimelineLooping,
                    LoopEnabled: true),
            ],
            "[1:a]atrim=start=0:end=5,asetpts=PTS-STARTPTS[src_out];[src_out]volume=1[src_gain];[2:a]atrim=start=0:end=5,asetpts=PTS-STARTPTS[bgm_out];[bgm_out]volume=0.6[bgm_gain];[src_gain][bgm_gain]amix=inputs=2:duration=longest:dropout_transition=0:normalize=1[amix_out]",
            "amix_out",
            true);

        string args = PreviewAudioMixCache.BuildAudioRenderArguments(@"C:\preview.wav", 5_000, plan);

        Assert.Contains("-f lavfi -i anullsrc=r=48000:cl=stereo", args);
        Assert.Contains("-i \"C:\\capture.mp4\"", args);
        Assert.Contains("-stream_loop -1 -i \"C:\\music.wav\"", args);
        Assert.Contains("[amix_out]atrim=start=0:end=5,asetpts=PTS-STARTPTS[preview_audio]", args);
        Assert.Contains("-map \"[preview_audio]\"", args);
        Assert.Contains("-c:a pcm_s16le", args);
    }

    [Fact]
    public void ProjectSourceTimelineEnvelope_AppliesSegmentVolumeRangesOnEditedTimeline()
    {
        var timeline = TimelineValidator.Compile(TimelineEditDocument.CreateDefault(4_000));
        var sourceEnvelope = new WaveformEnvelope([0.8f, 0.8f, 0.8f, 0.8f], 4_000);

        float[] projected = WaveformProjectionBuilder.ProjectSourceTimelineEnvelope(
            sourceEnvelope,
            timeline,
            0,
            [
                new SegmentVolumeRange
                {
                    Id = "duck",
                    Enabled = true,
                    EditedStartMs = 1_000,
                    EditedEndMs = 2_000,
                    Gain = 0.5,
                },
            ],
            4);

        Assert.Equal([0.8f, 0.4f, 0.8f, 0.8f], projected);
    }
}
