using System.Text.Json.Serialization;

namespace ScreenStudio.Core.Editing;

public sealed class WebcamLayoutEvent
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public double EditedStartMs { get; init; }

    public double EditedEndMs { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? EditedTimestampMs { get; init; }

    public WebcamLayoutMode Mode { get; init; } = WebcamLayoutMode.PictureInPicture;

    public bool Enabled { get; init; } = true;
}

public enum WebcamLayoutMode
{
    PictureInPicture,
    Hidden,
    FullScreen,
}
