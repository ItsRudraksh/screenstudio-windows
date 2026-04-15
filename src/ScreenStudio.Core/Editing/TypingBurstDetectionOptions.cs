namespace ScreenStudio.Core.Editing;

public sealed class TypingBurstDetectionOptions
{
    public double WindowDurationMs { get; init; } = 2000.0;
    public double WindowStepMs { get; init; } = 250.0;
    public int DenseWindowMinKeyCount { get; init; } = 6;
    public double DenseWindowMinKeysPerSecond { get; init; } = 3.0;
    public double MergeGapMs { get; init; } = 600.0;
    public double ClickSuppressionPaddingMs { get; init; } = 250.0;
    public double FinalMinDurationMs { get; init; } = 1500.0;
    public int FinalMinKeyCount { get; init; } = 6;
    public double FinalMinKeysPerSecond { get; init; } = 2.5;
    public double SuggestedSpeedFactor { get; init; } = 2.0;
}
