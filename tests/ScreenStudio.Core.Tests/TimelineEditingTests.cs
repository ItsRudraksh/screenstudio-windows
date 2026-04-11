using ScreenStudio.Core.Editing;

namespace ScreenStudio.Core.Tests;

public class TimelineEditingTests
{
    [Fact]
    public void Compile_DefaultDocument_ProducesSingleSegment()
    {
        var document = TimelineEditDocument.CreateDefault(10_000);

        var timeline = TimelineValidator.Compile(document);

        Assert.Equal(10_000, timeline.SourceDurationMs);
        Assert.Equal(10_000, timeline.EditedDurationMs, 3);
        Assert.Single(timeline.Segments);
        Assert.Equal(0, timeline.Segments[0].EditedStartMs, 3);
        Assert.Equal(10_000, timeline.Segments[0].EditedEndMs, 3);
    }

    [Fact]
    public void Compile_MergesAdjacentSegments_WithSameSpeed()
    {
        var document = new TimelineEditDocument
        {
            SourceDurationMs = 10_000,
            Segments =
            [
                new TimelineSegment { SourceStartMs = 0, SourceEndMs = 2_000, SpeedFactor = 1.0 },
                new TimelineSegment { SourceStartMs = 2_000, SourceEndMs = 5_000, SpeedFactor = 1.0 },
                new TimelineSegment { SourceStartMs = 5_000, SourceEndMs = 7_000, SpeedFactor = 2.0 },
            ],
        };

        var timeline = TimelineValidator.Compile(document);

        Assert.Equal(2, timeline.Segments.Count);
        Assert.Equal(0, timeline.Segments[0].SourceStartMs, 3);
        Assert.Equal(5_000, timeline.Segments[0].SourceEndMs, 3);
    }

    [Fact]
    public void Compile_RejectsOverlap()
    {
        var document = new TimelineEditDocument
        {
            SourceDurationMs = 10_000,
            Segments =
            [
                new TimelineSegment { SourceStartMs = 0, SourceEndMs = 4_000, SpeedFactor = 1.0 },
                new TimelineSegment { SourceStartMs = 3_000, SourceEndMs = 5_000, SpeedFactor = 1.0 },
            ],
        };

        Assert.Throws<InvalidDataException>(() => TimelineValidator.Compile(document));
    }

    [Fact]
    public void Mapper_MapsEditedToSource_AcrossSpeedChange()
    {
        var document = new TimelineEditDocument
        {
            SourceDurationMs = 10_000,
            Segments =
            [
                new TimelineSegment { SourceStartMs = 0, SourceEndMs = 4_000, SpeedFactor = 1.0 },
                new TimelineSegment { SourceStartMs = 4_000, SourceEndMs = 8_000, SpeedFactor = 2.0 },
            ],
        };

        var mapper = new TimelineMapper(TimelineValidator.Compile(document));

        Assert.Equal(1_500, mapper.MapEditedToSource(1_500), 3);
        Assert.Equal(5_000, mapper.MapEditedToSource(4_500), 3);
        Assert.Equal(6_000, mapper.MapEditedToSource(5_000), 3);
    }

    [Fact]
    public void CutSelection_RemovesEditedRange_AndPreservesOrder()
    {
        var updated = TimelineEditDocument.CreateDefault(10_000)
            .CutSelection(2_000, 4_000);

        var timeline = TimelineValidator.Compile(updated);

        Assert.Equal(8_000, timeline.EditedDurationMs, 3);
        Assert.Equal(2, timeline.Segments.Count);
        Assert.Equal(0, timeline.Segments[0].SourceStartMs, 3);
        Assert.Equal(2_000, timeline.Segments[0].SourceEndMs, 3);
        Assert.Equal(4_000, timeline.Segments[1].SourceStartMs, 3);
        Assert.Equal(10_000, timeline.Segments[1].SourceEndMs, 3);
    }

    [Fact]
    public void ApplySpeed_SplitsSegments_AndChangesEditedDuration()
    {
        var updated = TimelineEditDocument.CreateDefault(10_000)
            .ApplySpeed(2_000, 6_000, 2.0);

        var timeline = TimelineValidator.Compile(updated);

        Assert.Equal(3, timeline.Segments.Count);
        Assert.Equal(8_000, timeline.EditedDurationMs, 3);
        Assert.Equal(2.0, timeline.Segments[1].SpeedFactor, 3);
        Assert.Equal(2_000, timeline.Segments[1].SourceStartMs, 3);
        Assert.Equal(6_000, timeline.Segments[1].SourceEndMs, 3);
    }
}
