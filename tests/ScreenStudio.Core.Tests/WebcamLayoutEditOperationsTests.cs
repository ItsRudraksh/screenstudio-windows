using ScreenStudio.Core.Editing;

namespace ScreenStudio.Core.Tests;

public sealed class WebcamLayoutEditOperationsTests
{
    [Fact]
    public void AddEvent_InsertsEventInSortedOrder()
    {
        var document = CreateDocument(
            CreateEvent("later", 4_000, 5_000, WebcamLayoutMode.PictureInPicture),
            CreateEvent("earlier", 1_000, 2_000, WebcamLayoutMode.Hidden));

        var added = WebcamLayoutEditOperations.AddEvent(
            document,
            CreateEvent("middle", 2_500, 3_500, WebcamLayoutMode.FullScreen));

        Assert.Collection(
            added.Events,
            webcamEvent => Assert.Equal("earlier", webcamEvent.Id),
            webcamEvent => Assert.Equal("middle", webcamEvent.Id),
            webcamEvent => Assert.Equal("later", webcamEvent.Id));
    }

    [Fact]
    public void SetEventStart_ClampsAgainstPreviousRangeEnd()
    {
        var document = CreateDocument(
            CreateEvent("first", 1_000, 2_000, WebcamLayoutMode.PictureInPicture),
            CreateEvent("middle", 3_000, 4_000, WebcamLayoutMode.FullScreen),
            CreateEvent("last", 5_000, 6_000, WebcamLayoutMode.Hidden));

        var movedEarlier = WebcamLayoutEditOperations.SetEventStart(document, "middle", 500);

        Assert.True(movedEarlier.Events.Single(webcamEvent => webcamEvent.Id == "middle").EditedStartMs >= 2_000);
    }

    [Fact]
    public void SetEventEnd_ClampsAgainstNextRangeStart()
    {
        var document = CreateDocument(
            CreateEvent("first", 1_000, 2_000, WebcamLayoutMode.PictureInPicture),
            CreateEvent("middle", 3_000, 4_000, WebcamLayoutMode.FullScreen),
            CreateEvent("last", 5_000, 6_000, WebcamLayoutMode.Hidden));

        var movedLater = WebcamLayoutEditOperations.SetEventEnd(document, "middle", 8_000);

        Assert.True(movedLater.Events.Single(webcamEvent => webcamEvent.Id == "middle").EditedEndMs <= 5_000);
    }

    [Fact]
    public void MoveEvent_PreservesWidthAndClampsWithinNeighbors()
    {
        var document = CreateDocument(
            CreateEvent("first", 1_000, 2_000, WebcamLayoutMode.PictureInPicture),
            CreateEvent("middle", 3_000, 4_500, WebcamLayoutMode.FullScreen),
            CreateEvent("last", 6_000, 7_000, WebcamLayoutMode.Hidden));

        var moved = WebcamLayoutEditOperations.MoveEvent(document, "middle", 10_000);
        var middle = moved.Events.Single(webcamEvent => webcamEvent.Id == "middle");

        Assert.Equal(1_500, middle.EditedEndMs - middle.EditedStartMs, 3);
        Assert.True(middle.EditedEndMs <= 6_000);
    }

    [Fact]
    public void SetMode_PreservesIdAndOrdering()
    {
        var document = CreateDocument(
            CreateEvent("first", 1_000, 2_000, WebcamLayoutMode.PictureInPicture),
            CreateEvent("second", 3_000, 4_000, WebcamLayoutMode.Hidden));

        var updated = WebcamLayoutEditOperations.SetMode(document, "second", WebcamLayoutMode.FullScreen);

        Assert.Collection(
            updated.Events,
            webcamEvent =>
            {
                Assert.Equal("first", webcamEvent.Id);
                Assert.Equal(WebcamLayoutMode.PictureInPicture, webcamEvent.Mode);
            },
            webcamEvent =>
            {
                Assert.Equal("second", webcamEvent.Id);
                Assert.Equal(WebcamLayoutMode.FullScreen, webcamEvent.Mode);
            });
    }

    [Fact]
    public void DeleteEvent_RemovesOnlySelectedEvent()
    {
        var document = CreateDocument(
            CreateEvent("first", 1_000, 2_000, WebcamLayoutMode.PictureInPicture),
            CreateEvent("second", 3_000, 4_000, WebcamLayoutMode.FullScreen));

        var updated = WebcamLayoutEditOperations.DeleteEvent(document, "first");

        Assert.Single(updated.Events);
        Assert.Equal("second", updated.Events[0].Id);
    }

    [Fact]
    public void ClearEvents_RemovesAllEvents()
    {
        var document = CreateDocument(
            CreateEvent("first", 1_000, 2_000, WebcamLayoutMode.PictureInPicture),
            CreateEvent("second", 3_000, 4_000, WebcamLayoutMode.FullScreen));

        var cleared = WebcamLayoutEditOperations.ClearEvents(document);

        Assert.Empty(cleared.Events);
        Assert.Equal(document.SourceDurationMs, cleared.SourceDurationMs, 3);
        Assert.Equal(document.EditedDurationMs, cleared.EditedDurationMs, 3);
    }

    [Fact]
    public void RebaseEditedDuration_DropsCollapsedOutOfRangeEvents()
    {
        var document = CreateDocument(
            sourceDurationMs: 12_000,
            editedDurationMs: 12_000,
            CreateEvent("keep", 2_000, 4_000, WebcamLayoutMode.PictureInPicture),
            CreateEvent("trim", 10_000, 12_000, WebcamLayoutMode.FullScreen));

        var rebased = WebcamLayoutEditOperations.RebaseEditedDuration(document, 5_000);

        Assert.Single(rebased.Events);
        Assert.Equal("keep", rebased.Events[0].Id);
        Assert.Equal(5_000, rebased.EditedDurationMs, 3);
    }

    [Fact]
    public void RebaseEditedDuration_PreservesRangesWhenDurationExpands()
    {
        var document = CreateDocument(
            sourceDurationMs: 8_000,
            editedDurationMs: 8_000,
            CreateEvent("first", 2_000, 3_000, WebcamLayoutMode.Hidden),
            CreateEvent("second", 6_000, 7_000, WebcamLayoutMode.FullScreen));

        var rebased = WebcamLayoutEditOperations.RebaseEditedDuration(document, 12_000);

        Assert.Equal(12_000, rebased.EditedDurationMs, 3);
        Assert.Collection(
            rebased.Events,
            webcamEvent =>
            {
                Assert.Equal(2_000, webcamEvent.EditedStartMs, 3);
                Assert.Equal(3_000, webcamEvent.EditedEndMs, 3);
            },
            webcamEvent =>
            {
                Assert.Equal(6_000, webcamEvent.EditedStartMs, 3);
                Assert.Equal(7_000, webcamEvent.EditedEndMs, 3);
            });
    }

    private static WebcamLayoutDocument CreateDocument(params WebcamLayoutEvent[] events)
        => CreateDocument(sourceDurationMs: 10_000, editedDurationMs: 10_000, events);

    private static WebcamLayoutDocument CreateDocument(double sourceDurationMs, double editedDurationMs, params WebcamLayoutEvent[] events) => new()
    {
        SourceDurationMs = sourceDurationMs,
        EditedDurationMs = editedDurationMs,
        Events = events.ToList(),
    };

    private static WebcamLayoutEvent CreateEvent(string id, double startMs, double endMs, WebcamLayoutMode mode) => new()
    {
        Id = id,
        EditedStartMs = startMs,
        EditedEndMs = endMs,
        Mode = mode,
        Enabled = true,
    };
}
