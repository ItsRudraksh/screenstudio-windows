namespace ScreenStudio.Core.Models;

public sealed class FocusRegionSettings
{
    public bool Enabled { get; set; } = false;

    // Normalized source-space region (0.0 - 1.0).
    public float Left { get; set; } = 0.2f;
    public float Top { get; set; } = 0.2f;
    public float Width { get; set; } = 0.6f;
    public float Height { get; set; } = 0.6f;

    // 0.0 = no dim, 1.0 = fully black outside the region.
    public float OutsideDimOpacity { get; set; } = 0.5f;

    public FocusRegionSettings Clone() => new()
    {
        Enabled = Enabled,
        Left = Left,
        Top = Top,
        Width = Width,
        Height = Height,
        OutsideDimOpacity = OutsideDimOpacity,
    };
}
