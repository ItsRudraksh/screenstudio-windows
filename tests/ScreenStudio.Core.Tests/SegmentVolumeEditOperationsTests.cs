using ScreenStudio.Core.Editing;

namespace ScreenStudio.Core.Tests;

public sealed class SegmentVolumeEditOperationsTests
{
    [Fact]
    public void AddRange_InsertsRangeInSortedOrder()
    {
        var document = CreateDocument(
            CreateRange("later", 4_000, 5_000),
            CreateRange("earlier", 1_000, 2_000));

        var added = SegmentVolumeEditOperations.AddRange(
            document,
            CreateRange("middle", 2_500, 3_500));

        Assert.Collection(
            added.Ranges,
            range => Assert.Equal("earlier", range.Id),
            range => Assert.Equal("middle", range.Id),
            range => Assert.Equal("later", range.Id));
    }

    [Fact]
    public void SetRangeStart_ClampsAgainstPreviousRangeEnd()
    {
        var document = CreateDocument(
            CreateRange("first", 1_000, 2_000),
            CreateRange("middle", 3_000, 4_000),
            CreateRange("last", 5_000, 6_000));

        var movedEarlier = SegmentVolumeEditOperations.SetRangeStart(document, "middle", 500);

        Assert.True(movedEarlier.Ranges.Single(range => range.Id == "middle").EditedStartMs >= 2_000);
    }

    [Fact]
    public void SetRangeEnd_ClampsAgainstNextRangeStart()
    {
        var document = CreateDocument(
            CreateRange("first", 1_000, 2_000),
            CreateRange("middle", 3_000, 4_000),
            CreateRange("last", 5_000, 6_000));

        var movedLater = SegmentVolumeEditOperations.SetRangeEnd(document, "middle", 8_000);

        Assert.True(movedLater.Ranges.Single(range => range.Id == "middle").EditedEndMs <= 5_000);
    }

    [Fact]
    public void MoveRange_PreservesWidthAndClampsWithinNeighbors()
    {
        var document = CreateDocument(
            CreateRange("first", 1_000, 2_000),
            CreateRange("middle", 3_000, 4_500),
            CreateRange("last", 6_000, 7_000));

        var moved = SegmentVolumeEditOperations.MoveRange(document, "middle", 10_000);
        var middle = moved.Ranges.Single(range => range.Id == "middle");

        Assert.Equal(1_500, middle.EditedEndMs - middle.EditedStartMs, 3);
        Assert.True(middle.EditedEndMs <= 6_000);
    }

    [Fact]
    public void SetGain_ClampsRequestedValue()
    {
        var document = CreateDocument(CreateRange("middle", 3_000, 4_000, gain: 1.0));

        var updated = SegmentVolumeEditOperations.SetGain(document, "middle", 3.5);

        Assert.Equal(2.0, updated.Ranges.Single().Gain, 3);
    }

    [Fact]
    public void RebaseEditedDuration_DropsCollapsedOutOfRangeRanges()
    {
        var document = CreateDocument(
            sourceDurationMs: 12_000,
            editedDurationMs: 12_000,
            CreateRange("keep", 2_000, 4_000),
            CreateRange("trim", 10_000, 12_000));

        var rebased = SegmentVolumeEditOperations.RebaseEditedDuration(document, 5_000);

        Assert.Single(rebased.Ranges);
        Assert.Equal("keep", rebased.Ranges[0].Id);
        Assert.Equal(5_000, rebased.EditedDurationMs, 3);
    }

    private static SegmentVolumeDocument CreateDocument(params SegmentVolumeRange[] ranges)
        => CreateDocument(sourceDurationMs: 10_000, editedDurationMs: 10_000, ranges);

    private static SegmentVolumeDocument CreateDocument(double sourceDurationMs, double editedDurationMs, params SegmentVolumeRange[] ranges) => new()
    {
        SourceDurationMs = sourceDurationMs,
        EditedDurationMs = editedDurationMs,
        Ranges = ranges.ToList(),
    };

    private static SegmentVolumeRange CreateRange(string id, double startMs, double endMs, double gain = 1.0) => new()
    {
        Id = id,
        EditedStartMs = startMs,
        EditedEndMs = endMs,
        Enabled = true,
        Gain = gain,
    };
}
