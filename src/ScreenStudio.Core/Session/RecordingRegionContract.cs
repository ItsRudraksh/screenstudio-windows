using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Session;

public sealed class RecordingRegionContract
{
    public string? SourceDisplayName { get; init; }
    public int SourceWidth { get; init; }
    public int SourceHeight { get; init; }
    public int Left { get; init; }
    public int Top { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    public int Right => Left + Width;
    public int Bottom => Top + Height;

    public RecordingRegionContract Clone() => new()
    {
        SourceDisplayName = SourceDisplayName,
        SourceWidth = SourceWidth,
        SourceHeight = SourceHeight,
        Left = Left,
        Top = Top,
        Width = Width,
        Height = Height,
    };

    public CropRegionSettings ToCropRegionSettings()
    {
        Validate();

        return new CropRegionSettings
        {
            Enabled = true,
            Left = (float)Left / SourceWidth,
            Top = (float)Top / SourceHeight,
            Width = (float)Width / SourceWidth,
            Height = (float)Height / SourceHeight,
        };
    }

    public OutputRectF ToNormalizedRect()
        => SourceViewportMapper.ResolveNormalizedViewport(ToCropRegionSettings());

    public bool MatchesSource(string? displayName, int sourceWidth, int sourceHeight)
        => SourceWidth == sourceWidth
        && SourceHeight == sourceHeight
        && string.Equals(SourceDisplayName, displayName, StringComparison.OrdinalIgnoreCase);

    public void Validate()
    {
        if (SourceWidth <= 0 || SourceHeight <= 0)
            throw new InvalidDataException("Recording region source size must be positive.");

        if (Left < 0 || Top < 0)
            throw new InvalidDataException("Recording region origin must be non-negative.");

        if (Width <= 0 || Height <= 0)
            throw new InvalidDataException("Recording region size must be positive.");

        if (Right > SourceWidth || Bottom > SourceHeight)
            throw new InvalidDataException("Recording region must fit within the recorded source bounds.");
    }
}
