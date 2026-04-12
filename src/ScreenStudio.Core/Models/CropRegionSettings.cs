namespace ScreenStudio.Core.Models;

public sealed class CropRegionSettings
{
    public bool Enabled { get; set; } = false;

    // Normalized full-source crop region (0.0 - 1.0).
    public float Left { get; set; } = 0f;
    public float Top { get; set; } = 0f;
    public float Width { get; set; } = 1f;
    public float Height { get; set; } = 1f;

    public bool IsFullFrame(float tolerance = 0.0001f)
        => Math.Abs(Left) <= tolerance
        && Math.Abs(Top) <= tolerance
        && Math.Abs(Width - 1f) <= tolerance
        && Math.Abs(Height - 1f) <= tolerance;

    public CropRegionSettings Clone() => new()
    {
        Enabled = Enabled,
        Left = Left,
        Top = Top,
        Width = Width,
        Height = Height,
    };
}
