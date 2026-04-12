namespace ScreenStudio.Core.Editing;

public static class ManualZoomEditOperations
{
    private const double MinimumRegionDurationMs = 250;

    public static ManualZoomDocument AddRegion(ManualZoomDocument document, ManualZoomRegion region)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(region);

        return Normalize(document, [.. document.Regions, region]);
    }

    public static ManualZoomDocument MoveRegion(ManualZoomDocument document, string regionId, double deltaMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateRegion(document, regionId, (regions, index) =>
        {
            ManualZoomRegion current = regions[index];
            double durationMs = current.EditedEndMs - current.EditedStartMs;
            double requestedStartMs = current.EditedStartMs + deltaMs;

            double minStartMs = index > 0 ? regions[index - 1].EditedEndMs : 0;
            double maxStartMs = index < regions.Count - 1
                ? regions[index + 1].EditedStartMs - durationMs
                : Math.Max(0, document.EditedDurationMs - durationMs);

            double clampedStartMs = Clamp(requestedStartMs, minStartMs, Math.Max(minStartMs, maxStartMs));
            regions[index] = CopyRegion(
                current,
                editedStartMs: clampedStartMs,
                editedEndMs: clampedStartMs + durationMs);
        });
    }

    public static ManualZoomDocument ResizeRegionStart(ManualZoomDocument document, string regionId, double requestedStartMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateRegion(document, regionId, (regions, index) =>
        {
            ManualZoomRegion current = regions[index];
            double minStartMs = index > 0 ? regions[index - 1].EditedEndMs : 0;
            double maxStartMs = current.EditedEndMs - MinimumRegionDurationMs;
            double clampedStartMs = Clamp(requestedStartMs, minStartMs, Math.Max(minStartMs, maxStartMs));

            regions[index] = CopyRegion(current, editedStartMs: clampedStartMs);
        });
    }

    public static ManualZoomDocument ResizeRegionEnd(ManualZoomDocument document, string regionId, double requestedEndMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateRegion(document, regionId, (regions, index) =>
        {
            ManualZoomRegion current = regions[index];
            double minEndMs = current.EditedStartMs + MinimumRegionDurationMs;
            double maxEndMs = index < regions.Count - 1 ? regions[index + 1].EditedStartMs : document.EditedDurationMs;
            double clampedEndMs = Clamp(requestedEndMs, minEndMs, Math.Max(minEndMs, maxEndMs));

            regions[index] = CopyRegion(current, editedEndMs: clampedEndMs);
        });
    }

    public static ManualZoomDocument UpdateRegionGeometry(
        ManualZoomDocument document,
        string regionId,
        float left,
        float top,
        float width,
        float height,
        float? zoomLevelOverride)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UpdateRegion(document, regionId, (regions, index) =>
        {
            ManualZoomRegion current = regions[index];
            float explicitZoom = zoomLevelOverride ?? ManualZoomAuthoringMath.DeriveZoomOverrideFromRect(left, top, width, height);

            regions[index] = CopyRegion(
                current,
                left: left,
                top: top,
                width: width,
                height: height,
                zoomLevelOverride: explicitZoom);
        });
    }

    public static ManualZoomDocument DeleteRegion(ManualZoomDocument document, string regionId)
    {
        ArgumentNullException.ThrowIfNull(document);

        var regions = document.Regions
            .Where(region => !string.Equals(region.Id, regionId, StringComparison.Ordinal))
            .ToList();

        return Normalize(document, regions);
    }

    public static ManualZoomDocument ClearRegions(ManualZoomDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Normalize(document, []);
    }

    private static ManualZoomDocument UpdateRegion(
        ManualZoomDocument document,
        string regionId,
        Action<List<ManualZoomRegion>, int> update)
    {
        ArgumentNullException.ThrowIfNull(regionId);
        ArgumentNullException.ThrowIfNull(update);

        var regions = document.Regions.ToList();
        int index = regions.FindIndex(region => string.Equals(region.Id, regionId, StringComparison.Ordinal));
        if (index < 0)
            return ManualZoomValidator.Normalize(document);

        update(regions, index);
        return Normalize(document, regions);
    }

    private static ManualZoomDocument Normalize(ManualZoomDocument document, List<ManualZoomRegion> regions) =>
        ManualZoomValidator.Normalize(new ManualZoomDocument
        {
            SchemaVersion = document.SchemaVersion,
            SourceDurationMs = document.SourceDurationMs,
            EditedDurationMs = document.EditedDurationMs,
            Regions = regions,
        });

    private static double Clamp(double value, double min, double max)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return min;

        return Math.Min(max, Math.Max(min, value));
    }

    private static ManualZoomRegion CopyRegion(
        ManualZoomRegion region,
        double? editedStartMs = null,
        double? editedEndMs = null,
        float? left = null,
        float? top = null,
        float? width = null,
        float? height = null,
        float? zoomLevelOverride = null) => new()
        {
            Id = region.Id,
            Enabled = region.Enabled,
            EditedStartMs = editedStartMs ?? region.EditedStartMs,
            EditedEndMs = editedEndMs ?? region.EditedEndMs,
            Left = left ?? region.Left,
            Top = top ?? region.Top,
            Width = width ?? region.Width,
            Height = height ?? region.Height,
            ZoomLevelOverride = zoomLevelOverride ?? region.ZoomLevelOverride,
        };
}
