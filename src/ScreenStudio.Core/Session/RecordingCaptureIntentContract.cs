namespace ScreenStudio.Core.Session;

public sealed class RecordingCaptureIntentContract
{
    public const string RegionMode = "region";

    public string Mode { get; init; } = RegionMode;
    public string? TargetDisplayName { get; init; }
    public int TargetDisplayPixelWidth { get; init; }
    public int TargetDisplayPixelHeight { get; init; }
    public int TargetDisplayScalePercent { get; init; }
    public int TargetDisplayVirtualLeft { get; init; }
    public int TargetDisplayVirtualTop { get; init; }
    public int PixelLeft { get; init; }
    public int PixelTop { get; init; }
    public int PixelWidth { get; init; }
    public int PixelHeight { get; init; }
    public double NormalizedLeft { get; init; }
    public double NormalizedTop { get; init; }
    public double NormalizedWidth { get; init; }
    public double NormalizedHeight { get; init; }

    public int PixelRight => PixelLeft + PixelWidth;
    public int PixelBottom => PixelTop + PixelHeight;
    public double NormalizedRight => NormalizedLeft + NormalizedWidth;
    public double NormalizedBottom => NormalizedTop + NormalizedHeight;

    public RecordingCaptureIntentContract Clone() => new()
    {
        Mode = Mode,
        TargetDisplayName = TargetDisplayName,
        TargetDisplayPixelWidth = TargetDisplayPixelWidth,
        TargetDisplayPixelHeight = TargetDisplayPixelHeight,
        TargetDisplayScalePercent = TargetDisplayScalePercent,
        TargetDisplayVirtualLeft = TargetDisplayVirtualLeft,
        TargetDisplayVirtualTop = TargetDisplayVirtualTop,
        PixelLeft = PixelLeft,
        PixelTop = PixelTop,
        PixelWidth = PixelWidth,
        PixelHeight = PixelHeight,
        NormalizedLeft = NormalizedLeft,
        NormalizedTop = NormalizedTop,
        NormalizedWidth = NormalizedWidth,
        NormalizedHeight = NormalizedHeight,
    };

    public RecordingRegionContract ToRecordingRegionContract(string? displayName, int sourceWidth, int sourceHeight)
    {
        Validate();

        if (sourceWidth <= 0 || sourceHeight <= 0)
            throw new InvalidDataException("Recording capture intent requires a positive source size.");

        int left = Math.Clamp((int)Math.Round(NormalizedLeft * sourceWidth), 0, sourceWidth - 1);
        int top = Math.Clamp((int)Math.Round(NormalizedTop * sourceHeight), 0, sourceHeight - 1);
        int right = Math.Clamp((int)Math.Round(NormalizedRight * sourceWidth), left + 1, sourceWidth);
        int bottom = Math.Clamp((int)Math.Round(NormalizedBottom * sourceHeight), top + 1, sourceHeight);
        (left, top, right, bottom) = NormalizeToEncoderSafeBounds(left, top, right, bottom, sourceWidth, sourceHeight);

        return new RecordingRegionContract
        {
            SourceDisplayName = displayName,
            SourceWidth = sourceWidth,
            SourceHeight = sourceHeight,
            Left = left,
            Top = top,
            Width = right - left,
            Height = bottom - top,
        };
    }

    private static (int Left, int Top, int Right, int Bottom) NormalizeToEncoderSafeBounds(
        int left,
        int top,
        int right,
        int bottom,
        int sourceWidth,
        int sourceHeight)
    {
        if (((right - left) & 1) != 0)
        {
            if (right < sourceWidth)
                right++;
            else if (left > 0)
                left--;
        }

        if (((bottom - top) & 1) != 0)
        {
            if (bottom < sourceHeight)
                bottom++;
            else if (top > 0)
                top--;
        }

        return (left, top, right, bottom);
    }

    public void Validate()
    {
        if (!string.Equals(Mode, RegionMode, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Unsupported recording capture intent mode '{Mode}'.");

        if (TargetDisplayPixelWidth <= 0 || TargetDisplayPixelHeight <= 0)
            throw new InvalidDataException("Recording capture intent target display size must be positive.");

        if (TargetDisplayScalePercent <= 0)
            throw new InvalidDataException("Recording capture intent target display scale must be positive.");

        if (PixelLeft < 0 || PixelTop < 0)
            throw new InvalidDataException("Recording capture intent pixel origin must be non-negative.");

        if (PixelWidth <= 0 || PixelHeight <= 0)
            throw new InvalidDataException("Recording capture intent pixel size must be positive.");

        if (PixelRight > TargetDisplayPixelWidth || PixelBottom > TargetDisplayPixelHeight)
            throw new InvalidDataException("Recording capture intent pixel bounds must fit within the target display.");

        ValidateNormalizedRange(NormalizedLeft, nameof(NormalizedLeft));
        ValidateNormalizedRange(NormalizedTop, nameof(NormalizedTop));
        ValidateNormalizedRange(NormalizedWidth, nameof(NormalizedWidth));
        ValidateNormalizedRange(NormalizedHeight, nameof(NormalizedHeight));

        if (NormalizedWidth <= 0 || NormalizedHeight <= 0)
            throw new InvalidDataException("Recording capture intent normalized size must be positive.");

        if (NormalizedRight > 1.000001d || NormalizedBottom > 1.000001d)
            throw new InvalidDataException("Recording capture intent normalized bounds must fit within the target display.");
    }

    private static void ValidateNormalizedRange(double value, string fieldName)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0d || value > 1d)
            throw new InvalidDataException($"Recording capture intent field '{fieldName}' must be within [0, 1].");
    }
}
