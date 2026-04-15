using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Export;
using ScreenStudio.Core.PostProcessing;
using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public sealed class TypingBurstSuggestionEngineTests
{
    private static readonly TypingBurstDetectionOptions TestOptions = new()
    {
        WindowDurationMs = 800,
        WindowStepMs = 100,
        DenseWindowMinKeyCount = 3,
        DenseWindowMinKeysPerSecond = 3.0,
        MergeGapMs = 300,
        ClickSuppressionPaddingMs = 150,
        FinalMinDurationMs = 700,
        FinalMinKeyCount = 3,
        FinalMinKeysPerSecond = 3.0,
        SuggestedSpeedFactor = 2.0,
    };

    [Fact]
    public void Detect_FindsDenseTypingBurst()
    {
        var suggestions = Detect(
            BuildKeyboardEvents(1000, 1200, 1400, 1600, 1800),
            [],
            TimelineEditDocument.CreateDefault(5000),
            CreateMetadata(5000),
            TestOptions);

        var suggestion = Assert.Single(suggestions);
        Assert.True(suggestion.SourceStartMs < suggestion.SourceEndMs);
        Assert.Equal(2.0, suggestion.SuggestedSpeedFactor);
        Assert.True(suggestion.KeyCount >= 3);
        Assert.True(suggestion.KeysPerSecond >= 3.0);
    }

    [Fact]
    public void Detect_RejectsSparseTyping()
    {
        var suggestions = Detect(
            BuildKeyboardEvents(1000, 1700, 2600),
            [],
            TimelineEditDocument.CreateDefault(5000),
            CreateMetadata(5000),
            TestOptions);

        Assert.Empty(suggestions);
    }

    [Fact]
    public void Detect_SuppressesClickHeavyInteraction()
    {
        var suggestions = Detect(
            BuildKeyboardEvents(1000, 1200, 1400, 1600, 1800),
            BuildClicks(1300, 1700),
            TimelineEditDocument.CreateDefault(5000),
            CreateMetadata(5000),
            TestOptions);

        Assert.Empty(suggestions);
    }

    [Fact]
    public void Detect_MergesAdjacentTypingWindows()
    {
        var options = new TypingBurstDetectionOptions
        {
            WindowDurationMs = 800,
            WindowStepMs = 100,
            DenseWindowMinKeyCount = 3,
            DenseWindowMinKeysPerSecond = 3.0,
            MergeGapMs = 300,
            ClickSuppressionPaddingMs = 0,
            FinalMinDurationMs = 1400,
            FinalMinKeyCount = 6,
            FinalMinKeysPerSecond = 3.0,
            SuggestedSpeedFactor = 2.0,
        };

        var suggestions = Detect(
            BuildKeyboardEvents(1000, 1200, 1400, 1700, 1900, 2100),
            [],
            TimelineEditDocument.CreateDefault(5000),
            CreateMetadata(5000),
            options);

        var suggestion = Assert.Single(suggestions);
        Assert.True(suggestion.SourceDurationMs >= 1400);
        Assert.True(suggestion.KeyCount >= 6);
    }

    [Fact]
    public void Detect_IgnoresVeryShortBursts()
    {
        var options = new TypingBurstDetectionOptions
        {
            WindowDurationMs = 500,
            WindowStepMs = 100,
            DenseWindowMinKeyCount = 4,
            DenseWindowMinKeysPerSecond = 6.0,
            MergeGapMs = 200,
            ClickSuppressionPaddingMs = 0,
            FinalMinDurationMs = 1000,
            FinalMinKeyCount = 4,
            FinalMinKeysPerSecond = 4.0,
            SuggestedSpeedFactor = 2.0,
        };

        var suggestions = Detect(
            BuildKeyboardEvents(1000, 1100, 1200, 1300, 1400),
            [],
            TimelineEditDocument.CreateDefault(5000),
            CreateMetadata(5000),
            options);

        Assert.Empty(suggestions);
    }

    [Fact]
    public void Detect_MapsIntoEditedTimeline_AfterTrimAndCut()
    {
        var timeline = TimelineEditDocument.CreateDefault(10000);
        timeline = timeline.TrimStart(1000);
        timeline = timeline.CutSelection(1000, 1500);

        var suggestions = Detect(
            BuildKeyboardEvents(3000, 3200, 3400, 3600, 3800),
            [],
            timeline,
            CreateMetadata(10000),
            TestOptions);

        var suggestion = Assert.Single(suggestions);
        Assert.True(suggestion.EditedStartMs < suggestion.SourceStartMs);
        Assert.InRange(suggestion.SourceStartMs - suggestion.EditedStartMs, 1400, 1600);
    }

    [Fact]
    public void Detect_RecomputesEditedStart_AfterTrimBeforeBurst()
    {
        var baselineSuggestions = Detect(
            BuildKeyboardEvents(3000, 3200, 3400, 3600, 3800),
            [],
            TimelineEditDocument.CreateDefault(10000),
            CreateMetadata(10000),
            TestOptions);

        var timeline = TimelineEditDocument.CreateDefault(10000)
            .TrimStart(1000);

        var suggestions = Detect(
            BuildKeyboardEvents(3000, 3200, 3400, 3600, 3800),
            [],
            timeline,
            CreateMetadata(10000),
            TestOptions);

        var baselineSuggestion = Assert.Single(baselineSuggestions);
        var suggestion = Assert.Single(suggestions);
        Assert.Equal(baselineSuggestion.SourceStartMs, suggestion.SourceStartMs, 3);
        Assert.Equal(baselineSuggestion.SourceEndMs, suggestion.SourceEndMs, 3);
        Assert.Equal(baselineSuggestion.EditedStartMs - 1000, suggestion.EditedStartMs, 3);
        Assert.Equal(baselineSuggestion.EditedEndMs - 1000, suggestion.EditedEndMs, 3);
    }

    [Fact]
    public void Detect_SuppressesSuggestionsInsideSpeedAdjustedSegments()
    {
        var timeline = TimelineEditDocument.CreateDefault(10000)
            .ApplySpeed(0, 4000, 2.0);

        var suggestions = Detect(
            BuildKeyboardEvents(1000, 1200, 1400, 1600, 1800),
            [],
            timeline,
            CreateMetadata(10000),
            TestOptions);

        Assert.Empty(suggestions);
    }

    [Fact]
    public void Detect_RemovesSuggestion_WhenBurstSourceSpanIsSplitByCut()
    {
        var baselineSuggestions = Detect(
            BuildKeyboardEvents(1000, 1200, 1400, 1600, 1800),
            [],
            TimelineEditDocument.CreateDefault(10000),
            CreateMetadata(10000),
            TestOptions);

        var timeline = TimelineEditDocument.CreateDefault(10000)
            .CutSelection(1500, 1700);

        var suggestions = Detect(
            BuildKeyboardEvents(1000, 1200, 1400, 1600, 1800),
            [],
            timeline,
            CreateMetadata(10000),
            TestOptions);

        var baselineSuggestion = Assert.Single(baselineSuggestions);
        var suggestion = Assert.Single(suggestions);
        Assert.NotEqual(
            TypingBurstSuggestionReviewOperations.CreateReviewKey(baselineSuggestion),
            TypingBurstSuggestionReviewOperations.CreateReviewKey(suggestion));
        Assert.True(
            suggestion.SourceEndMs <= 1500 || suggestion.SourceStartMs >= 1700,
            "Recomputed suggestions should not span the removed source interval.");
    }

    [Fact]
    public void Detect_PreventsDuplicateOrOverlappingSuggestions()
    {
        var suggestions = Detect(
            BuildKeyboardEvents(1000, 1200, 1400, 1600, 1800, 4000, 4200, 4400, 4600, 4800),
            [],
            TimelineEditDocument.CreateDefault(7000),
            CreateMetadata(7000),
            TestOptions);

        Assert.Equal(2, suggestions.Count);
        Assert.True(suggestions[0].EditedEndMs <= suggestions[1].EditedStartMs);
    }

    private static IReadOnlyList<TypingBurstSuggestion> Detect(
        KeyboardEventData[] keyboardEvents,
        ClickEventData[] clickEvents,
        TimelineEditDocument timeline,
        SessionMetadata metadata,
        TypingBurstDetectionOptions options)
        => TypingBurstSuggestionEngine.Detect(keyboardEvents, clickEvents, timeline, metadata, options);

    private static KeyboardEventData[] BuildKeyboardEvents(params double[] keyDownTimesMs)
        => keyDownTimesMs
            .SelectMany(static timestampMs => new[]
            {
                new KeyboardEventData("A", 0x41, true, false, false, false, false, timestampMs),
                new KeyboardEventData("A", 0x41, false, false, false, false, false, timestampMs + 40),
            })
            .ToArray();

    private static ClickEventData[] BuildClicks(params double[] clickTimesMs)
        => clickTimesMs
            .Select(static timestampMs => new ClickEventData(100, 100, "left", true, timestampMs))
            .ToArray();

    private static SessionMetadata CreateMetadata(double durationMs) => new()
    {
        DurationMs = durationMs,
        KeyboardEventsCaptured = true,
        KeyboardTypingTelemetryCaptured = true,
    };
}
