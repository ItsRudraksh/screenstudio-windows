using ScreenStudio.Core.Editing;

namespace ScreenStudio.Core.PostProcessing;

public sealed class CursorVisibilityTimelineResolver
{
    private readonly CursorVisibilityRange[] _ranges;

    public CursorVisibilityTimelineResolver(CursorVisibilityDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        CursorVisibilityDocument normalized = CursorVisibilityValidator.Normalize(document);
        _ranges = normalized.Ranges
            .Where(range => range.Enabled)
            .OrderBy(range => range.EditedStartMs)
            .ThenBy(range => range.Id, StringComparer.Ordinal)
            .ToArray();
    }

    public bool IsHidden(double editedMs)
    {
        if (!double.IsFinite(editedMs) || _ranges.Length == 0)
            return false;

        foreach (CursorVisibilityRange range in _ranges)
        {
            if (editedMs < range.EditedStartMs)
                break;

            if (editedMs < range.EditedEndMs)
                return true;
        }

        return false;
    }
}
