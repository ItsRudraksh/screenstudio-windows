namespace ScreenStudio.Core.Editing;

public static class ManualZoomValidator
{
    private const double Epsilon = 0.0001;

    public static ManualZoomDocument Normalize(ManualZoomDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.SchemaVersion != ManualZoomDocument.CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported manual zoom schema version {document.SchemaVersion}. " +
                $"Expected {ManualZoomDocument.CurrentSchemaVersion}.");
        }

        if (double.IsNaN(document.SourceDurationMs) || double.IsInfinity(document.SourceDurationMs) || document.SourceDurationMs < 0)
            throw new InvalidDataException("Manual zoom document source duration must be a non-negative finite number.");

        double editedDurationMs = document.EditedDurationMs;
        if (editedDurationMs <= Epsilon)
            editedDurationMs = document.SourceDurationMs;

        if (double.IsNaN(editedDurationMs) || double.IsInfinity(editedDurationMs) || editedDurationMs < 0)
            throw new InvalidDataException("Manual zoom document edited duration must be a non-negative finite number.");

        var normalizedRegions = (document.Regions ?? [])
            .Select(NormalizeRegion)
            .OrderBy(region => region.EditedStartMs)
            .ThenBy(region => region.EditedEndMs)
            .ToList();

        ManualZoomRegion? previousEnabled = null;
        foreach (var region in normalizedRegions)
        {
            if (!region.Enabled)
                continue;

            if (previousEnabled is not null && region.EditedStartMs < previousEnabled.EditedEndMs - Epsilon)
            {
                throw new InvalidDataException(
                    $"Manual zoom regions '{previousEnabled.Id}' and '{region.Id}' overlap. " +
                    "Phase 7B requires non-overlapping enabled regions.");
            }

            previousEnabled = region;
        }

        return new ManualZoomDocument
        {
            SchemaVersion = ManualZoomDocument.CurrentSchemaVersion,
            SourceDurationMs = document.SourceDurationMs,
            EditedDurationMs = editedDurationMs,
            Regions = normalizedRegions,
        };
    }

    private static ManualZoomRegion NormalizeRegion(ManualZoomRegion? region)
    {
        if (region is null)
            throw new InvalidDataException("Manual zoom region cannot be null.");

        if (double.IsNaN(region.EditedStartMs) || double.IsInfinity(region.EditedStartMs) || region.EditedStartMs < 0)
            throw new InvalidDataException("Manual zoom region start must be a non-negative finite number.");

        if (double.IsNaN(region.EditedEndMs) || double.IsInfinity(region.EditedEndMs) || region.EditedEndMs <= region.EditedStartMs)
            throw new InvalidDataException("Manual zoom region end must be greater than its start.");

        float left = Clamp01(region.Left);
        float top = Clamp01(region.Top);
        float width = Clamp01(region.Width);
        float height = Clamp01(region.Height);

        width = Math.Min(width, 1f - left);
        height = Math.Min(height, 1f - top);

        if (width <= 0f || height <= 0f)
            throw new InvalidDataException("Manual zoom region geometry must occupy a positive normalized area.");

        float? zoomOverride = region.ZoomLevelOverride;
        if (zoomOverride.HasValue)
        {
            if (float.IsNaN(zoomOverride.Value) || float.IsInfinity(zoomOverride.Value))
                throw new InvalidDataException("Manual zoom region zoom override must be finite.");

            zoomOverride = Math.Max(1f, zoomOverride.Value);
        }

        return new ManualZoomRegion
        {
            Id = string.IsNullOrWhiteSpace(region.Id) ? Guid.NewGuid().ToString("N") : region.Id.Trim(),
            Enabled = region.Enabled,
            EditedStartMs = region.EditedStartMs,
            EditedEndMs = region.EditedEndMs,
            Left = left,
            Top = top,
            Width = width,
            Height = height,
            ZoomLevelOverride = zoomOverride,
        };
    }

    private static float Clamp01(float value) => Math.Clamp(value, 0f, 1f);
}
