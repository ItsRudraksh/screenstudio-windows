namespace ScreenStudio.Core.Editing;

public enum TypingBurstSuggestionApplicability
{
    Applicable,
    MissingFromTimeline,
    SplitByTimelineEdit,
    AlreadySpeedAdjusted,
}

public readonly record struct TypingBurstSuggestionReviewKey(
    long SourceStartUs,
    long SourceEndUs,
    int SuggestedSpeedFactorMilli);

public readonly record struct TypingBurstSuggestionResolution(
    TypingBurstSuggestionReviewKey ReviewKey,
    TypingBurstSuggestionApplicability Applicability,
    double? EditedStartMs,
    double? EditedEndMs)
{
    public bool IsApplicable => Applicability == TypingBurstSuggestionApplicability.Applicable;
}

public static class TypingBurstSuggestionReviewOperations
{
    private const double Epsilon = 0.0001;
    private const double NormalSpeedFactor = 1.0;

    public static TypingBurstSuggestionReviewKey CreateReviewKey(TypingBurstSuggestion suggestion)
    {
        ArgumentNullException.ThrowIfNull(suggestion);

        return new TypingBurstSuggestionReviewKey(
            NormalizeTimeComponent(suggestion.SourceStartMs),
            NormalizeTimeComponent(suggestion.SourceEndMs),
            NormalizeSpeedFactor(suggestion.SuggestedSpeedFactor));
    }

    public static TypingBurstSuggestionResolution Resolve(
        TypingBurstSuggestion suggestion,
        TimelineEditDocument timelineDocument)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        ArgumentNullException.ThrowIfNull(timelineDocument);

        var reviewKey = CreateReviewKey(suggestion);
        var compiledTimeline = TimelineValidator.Compile(timelineDocument);
        var overlappingSegments = compiledTimeline.Segments
            .Where(segment => segment.SourceEndMs > suggestion.SourceStartMs + Epsilon
                && segment.SourceStartMs < suggestion.SourceEndMs - Epsilon)
            .ToArray();

        if (overlappingSegments.Length == 0)
        {
            return new TypingBurstSuggestionResolution(
                reviewKey,
                TypingBurstSuggestionApplicability.MissingFromTimeline,
                null,
                null);
        }

        if (overlappingSegments.Length != 1)
        {
            bool overlapsEditedSegment = overlappingSegments.Any(segment =>
                Math.Abs(segment.SpeedFactor - NormalSpeedFactor) > Epsilon);

            return new TypingBurstSuggestionResolution(
                reviewKey,
                overlapsEditedSegment
                    ? TypingBurstSuggestionApplicability.AlreadySpeedAdjusted
                    : TypingBurstSuggestionApplicability.SplitByTimelineEdit,
                null,
                null);
        }

        var segment = overlappingSegments[0];
        bool fullyContained = segment.SourceStartMs <= suggestion.SourceStartMs + Epsilon
            && segment.SourceEndMs >= suggestion.SourceEndMs - Epsilon;
        if (!fullyContained)
        {
            return new TypingBurstSuggestionResolution(
                reviewKey,
                TypingBurstSuggestionApplicability.MissingFromTimeline,
                null,
                null);
        }

        if (Math.Abs(segment.SpeedFactor - NormalSpeedFactor) > Epsilon)
        {
            return new TypingBurstSuggestionResolution(
                reviewKey,
                TypingBurstSuggestionApplicability.AlreadySpeedAdjusted,
                null,
                null);
        }

        double editedStartMs = segment.EditedStartMs + (suggestion.SourceStartMs - segment.SourceStartMs) / segment.SpeedFactor;
        double editedEndMs = segment.EditedStartMs + (suggestion.SourceEndMs - segment.SourceStartMs) / segment.SpeedFactor;

        return new TypingBurstSuggestionResolution(
            reviewKey,
            TypingBurstSuggestionApplicability.Applicable,
            editedStartMs,
            editedEndMs);
    }

    private static long NormalizeTimeComponent(double value)
        => (long)Math.Round(value * 1000.0, MidpointRounding.AwayFromZero);

    private static int NormalizeSpeedFactor(double value)
        => (int)Math.Round(value * 1000.0, MidpointRounding.AwayFromZero);
}
