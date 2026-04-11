namespace ScreenStudio.Core.Export;

public sealed record AudioExportInput(
    string Path,
    double OffsetMs,
    double Gain,
    string LabelPrefix);

public sealed record AudioExportPlan(
    IReadOnlyList<AudioExportInput> Inputs,
    string FilterComplex,
    string FinalLabel,
    bool HasAudio);
