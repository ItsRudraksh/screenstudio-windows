using ScreenStudio.Core.Editing;

namespace ScreenStudio.Core.Tests;

public sealed class ManualZoomEditOperationsTests
{
    [Fact]
    public void CreateCenteredRectForZoom_UsesSourceAspectLockedNormalizedFrame()
    {
        var rect = ManualZoomAuthoringMath.CreateCenteredRectForZoom(2.0f);

        Assert.Equal(0.25f, rect.Left, 3);
        Assert.Equal(0.25f, rect.Top, 3);
        Assert.Equal(0.5f, rect.Width, 3);
        Assert.Equal(0.5f, rect.Height, 3);
    }

    [Fact]
    public void DeriveZoomOverrideFromRect_MapsFrameSizeBackToZoom()
    {
        float zoom = ManualZoomAuthoringMath.DeriveZoomOverrideFromRect(
            left: 0.25f,
            top: 0.25f,
            width: 0.5f,
            height: 0.5f);

        Assert.Equal(2.0f, zoom, 3);
    }

    [Fact]
    public void AddRegion_InsertsRegionInSortedOrder()
    {
        var document = CreateDocument(
            CreateRegion("later", 3_000, 4_000),
            CreateRegion("earlier", 500, 1_000));

        var added = ManualZoomEditOperations.AddRegion(
            document,
            CreateRegion("middle", 1_500, 2_500));

        Assert.Collection(
            added.Regions,
            region => Assert.Equal("earlier", region.Id),
            region => Assert.Equal("middle", region.Id),
            region => Assert.Equal("later", region.Id));
    }

    [Fact]
    public void MoveRegion_ClampsAgainstNeighborAndPreservesDuration()
    {
        var document = CreateDocument(
            CreateRegion("first", 500, 1_000),
            CreateRegion("second", 1_500, 2_500));

        var moved = ManualZoomEditOperations.MoveRegion(document, "first", deltaMs: 1_000);
        var first = moved.Regions.Single(region => region.Id == "first");

        Assert.Equal(1_000, first.EditedStartMs, 3);
        Assert.Equal(1_500, first.EditedEndMs, 3);
    }

    [Fact]
    public void ResizeRegionStart_ClampsToPreviousNeighborAndMinimumDuration()
    {
        var document = CreateDocument(
            CreateRegion("first", 500, 1_000),
            CreateRegion("second", 1_500, 2_500));

        var resized = ManualZoomEditOperations.ResizeRegionStart(document, "second", requestedStartMs: 750);
        var second = resized.Regions.Single(region => region.Id == "second");

        Assert.Equal(1_000, second.EditedStartMs, 3);
        Assert.Equal(2_500, second.EditedEndMs, 3);
    }

    [Fact]
    public void ResizeRegionEnd_ClampsToNextNeighbor()
    {
        var document = CreateDocument(
            CreateRegion("first", 500, 1_000),
            CreateRegion("second", 1_500, 2_500));

        var resized = ManualZoomEditOperations.ResizeRegionEnd(document, "first", requestedEndMs: 2_250);
        var first = resized.Regions.Single(region => region.Id == "first");

        Assert.Equal(500, first.EditedStartMs, 3);
        Assert.Equal(1_500, first.EditedEndMs, 3);
    }

    [Fact]
    public void MoveRegion_ClampsLastRegionAgainstEditedDuration_NotSourceDuration()
    {
        var document = CreateDocument(
            sourceDurationMs: 10_000,
            editedDurationMs: 14_000,
            CreateRegion("last", 12_000, 13_000));

        var moved = ManualZoomEditOperations.MoveRegion(document, "last", deltaMs: 5_000);
        var region = moved.Regions.Single();

        Assert.Equal(13_000, region.EditedStartMs, 3);
        Assert.Equal(14_000, region.EditedEndMs, 3);
    }

    [Fact]
    public void ResizeRegionEnd_ClampsLastRegionAgainstEditedDuration_NotSourceDuration()
    {
        var document = CreateDocument(
            sourceDurationMs: 10_000,
            editedDurationMs: 14_000,
            CreateRegion("last", 13_000, 13_500));

        var resized = ManualZoomEditOperations.ResizeRegionEnd(document, "last", requestedEndMs: 20_000);
        var region = resized.Regions.Single();

        Assert.Equal(13_000, region.EditedStartMs, 3);
        Assert.Equal(14_000, region.EditedEndMs, 3);
    }

    [Fact]
    public void UpdateRegionGeometry_NormalizesRectAndStoresExplicitZoomOverride()
    {
        var document = CreateDocument(CreateRegion("region", 1_000, 2_000));

        var updated = ManualZoomEditOperations.UpdateRegionGeometry(
            document,
            "region",
            left: 0.4f,
            top: 0.4f,
            width: 0.3f,
            height: 0.3f,
            zoomLevelOverride: 2.75f);

        var region = updated.Regions.Single();
        Assert.Equal(0.4f, region.Left, 3);
        Assert.Equal(0.4f, region.Top, 3);
        Assert.Equal(0.3f, region.Width, 3);
        Assert.Equal(0.3f, region.Height, 3);
        Assert.NotNull(region.ZoomLevelOverride);
        Assert.Equal(2.75f, region.ZoomLevelOverride.Value, 3);
    }

    [Fact]
    public void DeleteRegion_RemovesOnlySelectedRegion()
    {
        var document = CreateDocument(
            CreateRegion("first", 500, 1_000),
            CreateRegion("second", 1_500, 2_500));

        var updated = ManualZoomEditOperations.DeleteRegion(document, "first");

        Assert.Single(updated.Regions);
        Assert.Equal("second", updated.Regions[0].Id);
    }

    [Fact]
    public void ClearRegions_RemovesAllRegions()
    {
        var document = CreateDocument(
            CreateRegion("first", 500, 1_000),
            CreateRegion("second", 1_500, 2_500));

        var cleared = ManualZoomEditOperations.ClearRegions(document);

        Assert.Empty(cleared.Regions);
        Assert.Equal(document.SourceDurationMs, cleared.SourceDurationMs, 3);
        Assert.Equal(document.EditedDurationMs, cleared.EditedDurationMs, 3);
    }

    private static ManualZoomDocument CreateDocument(params ManualZoomRegion[] regions)
        => CreateDocument(sourceDurationMs: 10_000, editedDurationMs: 10_000, regions);

    private static ManualZoomDocument CreateDocument(double sourceDurationMs, double editedDurationMs, params ManualZoomRegion[] regions) => new()
    {
        SourceDurationMs = sourceDurationMs,
        EditedDurationMs = editedDurationMs,
        Regions = regions.ToList(),
    };

    private static ManualZoomRegion CreateRegion(string id, double startMs, double endMs) => new()
    {
        Id = id,
        EditedStartMs = startMs,
        EditedEndMs = endMs,
        Left = 0.25f,
        Top = 0.25f,
        Width = 0.5f,
        Height = 0.5f,
    };
}
