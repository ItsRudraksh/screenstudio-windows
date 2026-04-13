using ScreenStudio.Core.Editing;

namespace ScreenStudio.Core.PostProcessing;

public sealed class WebcamLayoutTimelineResolver
{
    private readonly IReadOnlyList<WebcamLayoutEvent> _events;

    public WebcamLayoutTimelineResolver(WebcamLayoutDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var normalized = WebcamLayoutValidator.Normalize(document);
        _events = normalized.Events
            .Where(e => e.Enabled)
            .OrderBy(e => e.EditedStartMs)
            .ToArray();
    }

    public WebcamLayoutMode Resolve(double editedMs)
    {
        if (double.IsNaN(editedMs) || double.IsInfinity(editedMs) || _events.Count == 0)
            return WebcamLayoutMode.PictureInPicture;

        WebcamLayoutMode mode = WebcamLayoutMode.PictureInPicture;
        for (int i = 0; i < _events.Count; i++)
        {
            if (_events[i].EditedStartMs > editedMs)
                break;

            if (editedMs < _events[i].EditedEndMs)
            {
                mode = _events[i].Mode;
                break;
            }
        }

        return mode;
    }
}
