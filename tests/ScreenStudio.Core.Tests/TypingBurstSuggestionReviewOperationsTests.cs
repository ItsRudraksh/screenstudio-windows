using ScreenStudio.Core.Editing;

namespace ScreenStudio.Core.Tests;

public sealed class TypingBurstSuggestionReviewOperationsTests
{
    private static readonly TypingBurstSuggestion Suggestion = new(
        SourceStartMs: 1_000,
        SourceEndMs: 2_000,
        EditedStartMs: 1_000,
        EditedEndMs: 2_000,
        SuggestedSpeedFactor: 2.0,
        KeyCount: 6,
        KeysPerSecond: 6.0);

    [Fact]
    public void Resolve_DefaultTimeline_ReturnsApplicable()
    {
        var resolution = TypingBurstSuggestionReviewOperations.Resolve(
            Suggestion,
            TimelineEditDocument.CreateDefault(5_000));

        Assert.True(resolution.IsApplicable);
        Assert.Equal(TypingBurstSuggestionApplicability.Applicable, resolution.Applicability);
        Assert.NotNull(resolution.EditedStartMs);
        Assert.NotNull(resolution.EditedEndMs);
        Assert.Equal(1_000, resolution.EditedStartMs.Value, 3);
        Assert.Equal(2_000, resolution.EditedEndMs.Value, 3);
    }

    [Fact]
    public void Resolve_TrimBeforeSuggestion_RebasesEditedRangeAndStaysApplicable()
    {
        var timeline = TimelineEditDocument.CreateDefault(5_000)
            .TrimStart(500);

        var resolution = TypingBurstSuggestionReviewOperations.Resolve(Suggestion, timeline);

        Assert.True(resolution.IsApplicable);
        Assert.NotNull(resolution.EditedStartMs);
        Assert.NotNull(resolution.EditedEndMs);
        Assert.Equal(500, resolution.EditedStartMs.Value, 3);
        Assert.Equal(1_500, resolution.EditedEndMs.Value, 3);
    }

    [Fact]
    public void Resolve_SpeedEditOverSuggestion_BecomesAlreadySpeedAdjusted()
    {
        var timeline = TimelineEditDocument.CreateDefault(5_000)
            .ApplySpeed(1_000, 2_000, 2.0);

        var resolution = TypingBurstSuggestionReviewOperations.Resolve(Suggestion, timeline);

        Assert.False(resolution.IsApplicable);
        Assert.Equal(TypingBurstSuggestionApplicability.AlreadySpeedAdjusted, resolution.Applicability);
        Assert.Null(resolution.EditedStartMs);
        Assert.Null(resolution.EditedEndMs);
    }

    [Fact]
    public void Resolve_CutInsideSuggestion_BecomesSplitByTimelineEdit()
    {
        var timeline = TimelineEditDocument.CreateDefault(5_000)
            .CutSelection(1_400, 1_600);

        var resolution = TypingBurstSuggestionReviewOperations.Resolve(Suggestion, timeline);

        Assert.False(resolution.IsApplicable);
        Assert.Equal(TypingBurstSuggestionApplicability.SplitByTimelineEdit, resolution.Applicability);
    }

    [Fact]
    public void Resolve_TrimPastSuggestionStart_BecomesMissingFromTimeline()
    {
        var timeline = TimelineEditDocument.CreateDefault(5_000)
            .TrimStart(1_500);

        var resolution = TypingBurstSuggestionReviewOperations.Resolve(Suggestion, timeline);

        Assert.False(resolution.IsApplicable);
        Assert.Equal(TypingBurstSuggestionApplicability.MissingFromTimeline, resolution.Applicability);
    }
}
