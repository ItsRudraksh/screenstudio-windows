using ScreenStudio.Core.Editing;

namespace ScreenStudio.Core.Export;

public enum AudioInputTimingMode
{
    SourceTimeline,
    EditedTimelineLooping,
    EditedTimelineOneShot,
}

public enum AudioExportInputRole
{
    SystemAudio,
    MicrophoneAudio,
    ImportedPrimaryAudio,
    BackgroundMusic,
    ClickSounds,
}

public sealed record AudioExportInput(
    string Path,
    double OffsetMs,
    double Gain,
    string LabelPrefix,
    AudioExportInputRole Role,
    AudioInputTimingMode TimingMode,
    bool LoopEnabled = false,
    IReadOnlyList<double>? TriggerOffsetsMs = null,
    IReadOnlyList<SegmentVolumeRange>? SegmentVolumeRanges = null,
    double? ValidSourceStartMs = null,
    double? ValidSourceEndMs = null,
    double? PlacementEditedStartMs = null);

public sealed record AudioExportPlan(
    IReadOnlyList<AudioExportInput> Inputs,
    string FilterComplex,
    string FinalLabel,
    bool HasAudio,
    IReadOnlyList<string>? Warnings = null);
