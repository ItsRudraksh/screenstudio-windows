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

    public bool TryGetExitFadeProgress(double editedMs, double fadeDurationMs, out float progress)
    {
        progress = 1f;

        if (!double.IsFinite(editedMs)
            || !double.IsFinite(fadeDurationMs)
            || fadeDurationMs <= 0
            || _ranges.Length == 0
            || IsHidden(editedMs))
        {
            return false;
        }

        for (int i = _ranges.Length - 1; i >= 0; i--)
        {
            CursorVisibilityRange range = _ranges[i];
            double deltaMs = editedMs - range.EditedEndMs;
            if (deltaMs < 0)
                continue;

            if (deltaMs > fadeDurationMs)
                return false;

            progress = (float)Math.Clamp(deltaMs / fadeDurationMs, 0d, 1d);
            return true;
        }

        return false;
    }
}
