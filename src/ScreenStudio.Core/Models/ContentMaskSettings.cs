namespace ScreenStudio.Core.Models;

public sealed class ContentMaskSettings
{
    public bool Enabled { get; set; } = false;

    // Normalized source-space region (0.0 - 1.0).
    public float Left { get; set; } = 0.2f;
    public float Top { get; set; } = 0.2f;
    public float Width { get; set; } = 0.6f;
    public float Height { get; set; } = 0.6f;

    // 0.0 = transparent, 1.0 = fully black/redacted.
    public float Opacity { get; set; } = 1f;

    public ContentMaskSettings Clone() => new()
    {
        Enabled = Enabled,
        Left = Left,
        Top = Top,
        Width = Width,
        Height = Height,
        Opacity = Opacity,
    };
}
