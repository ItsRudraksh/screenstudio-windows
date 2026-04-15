namespace ScreenStudio.Core.Editing;

public sealed record TypingBurstSuggestion(
    double SourceStartMs,
    double SourceEndMs,
    double EditedStartMs,
    double EditedEndMs,
    double SuggestedSpeedFactor,
    int KeyCount,
    double KeysPerSecond)
{
    public double SourceDurationMs => SourceEndMs - SourceStartMs;

    public double EditedDurationMs => EditedEndMs - EditedStartMs;
}
