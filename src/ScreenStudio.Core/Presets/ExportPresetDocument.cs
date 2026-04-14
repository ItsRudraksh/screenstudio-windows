using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Presets;

public sealed class ExportPresetDocument
{
    public const int CurrentSchemaVersion = 1;
    private const string NumericWarning = "Preset contained out-of-range numeric values. Safe defaults were applied.";
    private const string EnumWarning = "Preset contained unsupported option values. Safe defaults were applied.";
    private const string RegionWarning = "Preset contained out-of-range region settings. Safe defaults were applied.";
    private const string AssetWarning = "Preset references local asset paths that may need review on this machine.";

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public required string PresetId { get; init; }

    public required string Name { get; init; }

    public DateTime CreatedUtc { get; init; }

    public DateTime UpdatedUtc { get; init; }

    public required ExportSettings Settings { get; init; }

    public ExportPresetSummary ToSummary() => new(PresetId, Name, CreatedUtc, UpdatedUtc);

    public ExportPresetDocument Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        PresetId = PresetId,
        Name = Name,
        CreatedUtc = CreatedUtc,
        UpdatedUtc = UpdatedUtc,
        Settings = Settings.Clone(),
    };

    public static ExportSettings NormalizeSettingsForStorage(ExportSettings settings)
        => NormalizeSettingsForStorageWithWarnings(settings).Settings;

    public static ExportPresetSettingsNormalizationResult NormalizeSettingsForStorageWithWarnings(ExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var defaults = new ExportSettings();
        var source = settings.Clone();
        var normalized = defaults.Clone();
        var warnings = new HashSet<string>(StringComparer.Ordinal);

        normalized.BackgroundKind = NormalizeEnum(source.BackgroundKind, defaults.BackgroundKind, warnings, EnumWarning);
        normalized.BackgroundColor = source.BackgroundColor;
        normalized.BackgroundGradientEndColor = source.BackgroundGradientEndColor;
        normalized.UseGradientBackground = source.UseGradientBackground;
        normalized.BackgroundImagePath = NormalizeOptionalPath(source.BackgroundImagePath, warnings);
        normalized.BackgroundImageFitMode = NormalizeEnum(source.BackgroundImageFitMode, defaults.BackgroundImageFitMode, warnings, EnumWarning);

        normalized.Padding = NormalizeIntAtLeast(source.Padding, defaults.Padding, 0, warnings, NumericWarning);
        normalized.CornerRadius = NormalizeFloatAtLeast(source.CornerRadius, defaults.CornerRadius, 0f, warnings, NumericWarning);
        normalized.ShadowBlurRadius = NormalizeFloatAtLeast(source.ShadowBlurRadius, defaults.ShadowBlurRadius, 0f, warnings, NumericWarning);
        normalized.ShadowOffsetX = NormalizeFiniteFloat(source.ShadowOffsetX, defaults.ShadowOffsetX, warnings, NumericWarning);
        normalized.ShadowOffsetY = NormalizeFiniteFloat(source.ShadowOffsetY, defaults.ShadowOffsetY, warnings, NumericWarning);
        normalized.ShadowOpacity = NormalizeUnitFloat(source.ShadowOpacity, defaults.ShadowOpacity, warnings, NumericWarning);

        normalized.CursorSmoothingEnabled = source.CursorSmoothingEnabled;
        normalized.CursorSmoothingTension = NormalizeUnitFloat(source.CursorSmoothingTension, defaults.CursorSmoothingTension, warnings, NumericWarning);
        normalized.CursorScale = NormalizeFloatGreaterThan(source.CursorScale, defaults.CursorScale, 0f, warnings, NumericWarning);
        normalized.CursorIdleHideEnabled = source.CursorIdleHideEnabled;
        normalized.CursorIdleDelayMs = NormalizeIntAtLeast(source.CursorIdleDelayMs, defaults.CursorIdleDelayMs, 0, warnings, NumericWarning);
        normalized.CursorIdleFadeOutMs = NormalizeIntAtLeast(source.CursorIdleFadeOutMs, defaults.CursorIdleFadeOutMs, 0, warnings, NumericWarning);
        normalized.CursorIdleFadeInMs = NormalizeIntAtLeast(source.CursorIdleFadeInMs, defaults.CursorIdleFadeInMs, 0, warnings, NumericWarning);
        normalized.CustomCursorImagePath = NormalizeOptionalPath(source.CustomCursorImagePath, warnings);
        normalized.CustomCursorHotspot = NormalizeEnum(source.CustomCursorHotspot, defaults.CustomCursorHotspot, warnings, EnumWarning);

        normalized.ZoomEnabled = source.ZoomEnabled;
        normalized.ZoomLevel = NormalizeFloatGreaterThan(source.ZoomLevel, defaults.ZoomLevel, 0f, warnings, NumericWarning);
        normalized.ZoomHoldDurationMs = NormalizeIntAtLeast(source.ZoomHoldDurationMs, defaults.ZoomHoldDurationMs, 0, warnings, NumericWarning);
        normalized.ZoomTransitionDurationMs = NormalizeIntAtLeast(source.ZoomTransitionDurationMs, defaults.ZoomTransitionDurationMs, 0, warnings, NumericWarning);
        normalized.ZoomAnimationStyle = NormalizeEnum(source.ZoomAnimationStyle, defaults.ZoomAnimationStyle, warnings, EnumWarning);
        normalized.ZoomAnimationSpeedPreset = NormalizeEnum(source.ZoomAnimationSpeedPreset, defaults.ZoomAnimationSpeedPreset, warnings, EnumWarning);
        normalized.CropRegion = NormalizeCropRegion(source.CropRegion, defaults.CropRegion, warnings);
        normalized.FocusRegion = NormalizeFocusRegion(source.FocusRegion, defaults.FocusRegion, warnings);
        normalized.ContentMask = NormalizeContentMask(source.ContentMask, defaults.ContentMask, warnings);

        normalized.MotionBlurEnabled = source.MotionBlurEnabled;
        normalized.MotionBlurMode = NormalizeEnum(source.MotionBlurMode, defaults.MotionBlurMode, warnings, EnumWarning);
        normalized.MotionBlurIntensity = NormalizeUnitFloat(source.MotionBlurIntensity, defaults.MotionBlurIntensity, warnings, NumericWarning);
        normalized.MotionBlurThreshold = NormalizeFloatAtLeast(source.MotionBlurThreshold, defaults.MotionBlurThreshold, 0f, warnings, NumericWarning);
        normalized.MotionBlurMaxSigma = NormalizeFloatAtLeast(source.MotionBlurMaxSigma, defaults.MotionBlurMaxSigma, 0f, warnings, NumericWarning);

        normalized.KeyboardHudEnabled = source.KeyboardHudEnabled;
        normalized.KeyboardHudDurationMs = NormalizeIntAtLeast(source.KeyboardHudDurationMs, defaults.KeyboardHudDurationMs, 0, warnings, NumericWarning);
        normalized.KeyboardHudBackgroundColor = source.KeyboardHudBackgroundColor;
        normalized.KeyboardHudTextColor = source.KeyboardHudTextColor;
        normalized.KeyboardHudFontSize = NormalizeFloatGreaterThan(source.KeyboardHudFontSize, defaults.KeyboardHudFontSize, 0f, warnings, NumericWarning);

        normalized.WebcamPipEnabled = source.WebcamPipEnabled;
        normalized.WebcamShape = NormalizeEnum(source.WebcamShape, defaults.WebcamShape, warnings, EnumWarning);
        normalized.WebcamPosition = NormalizeEnum(source.WebcamPosition, defaults.WebcamPosition, warnings, EnumWarning);
        normalized.WebcamSizePercent = NormalizeFloatRange(source.WebcamSizePercent, defaults.WebcamSizePercent, 0.10f, 0.40f, warnings, NumericWarning);
        normalized.WebcamBorderColor = source.WebcamBorderColor;
        normalized.WebcamBorderWidth = NormalizeFloatAtLeast(source.WebcamBorderWidth, defaults.WebcamBorderWidth, 0f, warnings, NumericWarning);
        normalized.WebcamReactivePipEnabled = source.WebcamReactivePipEnabled;
        normalized.WebcamReactiveInfluenceMarginPx = NormalizeIntAtLeast(source.WebcamReactiveInfluenceMarginPx, defaults.WebcamReactiveInfluenceMarginPx, 0, warnings, NumericWarning);
        normalized.WebcamReactiveMaxOffsetPx = NormalizeIntAtLeast(source.WebcamReactiveMaxOffsetPx, defaults.WebcamReactiveMaxOffsetPx, 0, warnings, NumericWarning);
        normalized.WebcamReactiveMinScale = NormalizeFloatRange(source.WebcamReactiveMinScale, defaults.WebcamReactiveMinScale, 0f, 1f, warnings, NumericWarning);

        normalized.ClickIndicatorEnabled = source.ClickIndicatorEnabled;
        normalized.ClickIndicatorStyle = NormalizeEnum(source.ClickIndicatorStyle, defaults.ClickIndicatorStyle, warnings, EnumWarning);
        normalized.ClickIndicatorColor = source.ClickIndicatorColor;
        normalized.ClickIndicatorDurationMs = NormalizeIntAtLeast(source.ClickIndicatorDurationMs, defaults.ClickIndicatorDurationMs, 0, warnings, NumericWarning);
        normalized.ClickIndicatorMaxRadius = NormalizeFloatAtLeast(source.ClickIndicatorMaxRadius, defaults.ClickIndicatorMaxRadius, 0f, warnings, NumericWarning);

        normalized.SystemAudioEnabled = source.SystemAudioEnabled;
        normalized.MicrophoneAudioEnabled = source.MicrophoneAudioEnabled;
        normalized.SystemAudioGain = NormalizeFloatRange(source.SystemAudioGain, defaults.SystemAudioGain, 0f, 2f, warnings, NumericWarning);
        normalized.MicrophoneAudioGain = NormalizeFloatRange(source.MicrophoneAudioGain, defaults.MicrophoneAudioGain, 0f, 2f, warnings, NumericWarning);
        normalized.BackgroundMusicEnabled = source.BackgroundMusicEnabled;
        normalized.BackgroundMusicPath = NormalizeOptionalPath(source.BackgroundMusicPath, warnings);
        normalized.BackgroundMusicGain = NormalizeFloatRange(source.BackgroundMusicGain, defaults.BackgroundMusicGain, 0f, 2f, warnings, NumericWarning);
        normalized.ClickSoundsEnabled = source.ClickSoundsEnabled;
        normalized.ClickSoundGain = NormalizeFloatRange(source.ClickSoundGain, defaults.ClickSoundGain, 0f, 2f, warnings, NumericWarning);
        normalized.AudioPolishMode = NormalizeEnum(source.AudioPolishMode, defaults.AudioPolishMode, warnings, EnumWarning);

        normalized.OutputLayoutPreset = NormalizeEnum(source.OutputLayoutPreset, defaults.OutputLayoutPreset, warnings, EnumWarning);
        normalized.PlatformExportPreset = PlatformExportPreset.Custom;
        normalized.OutputWidth = NormalizeIntAtLeast(source.OutputWidth, defaults.OutputWidth, 0, warnings, NumericWarning);
        normalized.OutputHeight = NormalizeIntAtLeast(source.OutputHeight, defaults.OutputHeight, 0, warnings, NumericWarning);
        normalized.OutputFps = NormalizeIntAtLeast(source.OutputFps, defaults.OutputFps, 0, warnings, NumericWarning);
        normalized.OutputBitrateMbps = NormalizeIntAtLeast(source.OutputBitrateMbps, defaults.OutputBitrateMbps, 1, warnings, NumericWarning);
        normalized.OutputFormat = NormalizeEnum(source.OutputFormat, defaults.OutputFormat, warnings, EnumWarning);
        normalized.Gif = NormalizeGif(source.Gif, defaults.Gif, warnings);

        return new ExportPresetSettingsNormalizationResult(normalized, warnings.ToArray());
    }

    private static T NormalizeEnum<T>(T value, T fallback, HashSet<string> warnings, string warning)
        where T : struct, Enum
    {
        if (Enum.IsDefined(typeof(T), value))
            return value;

        warnings.Add(warning);
        return fallback;
    }

    private static int NormalizeIntAtLeast(int value, int fallback, int minimum, HashSet<string> warnings, string warning)
    {
        if (value >= minimum)
            return value;

        warnings.Add(warning);
        return fallback;
    }

    private static float NormalizeFiniteFloat(float value, float fallback, HashSet<string> warnings, string warning)
    {
        if (float.IsFinite(value))
            return value;

        warnings.Add(warning);
        return fallback;
    }

    private static float NormalizeFloatAtLeast(float value, float fallback, float minimum, HashSet<string> warnings, string warning)
    {
        if (float.IsFinite(value) && value >= minimum)
            return value;

        warnings.Add(warning);
        return fallback;
    }

    private static float NormalizeFloatGreaterThan(float value, float fallback, float minimumExclusive, HashSet<string> warnings, string warning)
    {
        if (float.IsFinite(value) && value > minimumExclusive)
            return value;

        warnings.Add(warning);
        return fallback;
    }

    private static float NormalizeUnitFloat(float value, float fallback, HashSet<string> warnings, string warning)
        => NormalizeFloatRange(value, fallback, 0f, 1f, warnings, warning);

    private static float NormalizeFloatRange(float value, float fallback, float minimum, float maximum, HashSet<string> warnings, string warning)
    {
        if (float.IsFinite(value) && value >= minimum && value <= maximum)
            return value;

        warnings.Add(warning);
        return fallback;
    }

    private static string? NormalizeOptionalPath(string? value, HashSet<string> warnings)
    {
        string? normalized = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (!string.IsNullOrWhiteSpace(normalized))
            warnings.Add(AssetWarning);

        return normalized;
    }

    private static CropRegionSettings NormalizeCropRegion(CropRegionSettings? value, CropRegionSettings fallback, HashSet<string> warnings)
    {
        if (value is null)
        {
            warnings.Add(RegionWarning);
            return fallback.Clone();
        }

        bool adjusted = false;
        float left = NormalizeNormalizedCoordinate(value.Left, fallback.Left, ref adjusted);
        float top = NormalizeNormalizedCoordinate(value.Top, fallback.Top, ref adjusted);
        float width = NormalizeNormalizedSpan(value.Width, fallback.Width, ref adjusted);
        float height = NormalizeNormalizedSpan(value.Height, fallback.Height, ref adjusted);

        if (left + width > 1f)
        {
            width = Math.Max(0.0001f, 1f - left);
            adjusted = true;
        }

        if (top + height > 1f)
        {
            height = Math.Max(0.0001f, 1f - top);
            adjusted = true;
        }

        if (adjusted)
            warnings.Add(RegionWarning);

        return new CropRegionSettings
        {
            Enabled = value.Enabled,
            Left = left,
            Top = top,
            Width = width,
            Height = height,
        };
    }

    private static FocusRegionSettings NormalizeFocusRegion(FocusRegionSettings? value, FocusRegionSettings fallback, HashSet<string> warnings)
    {
        if (value is null)
        {
            warnings.Add(RegionWarning);
            return fallback.Clone();
        }

        bool adjusted = false;
        float left = NormalizeNormalizedCoordinate(value.Left, fallback.Left, ref adjusted);
        float top = NormalizeNormalizedCoordinate(value.Top, fallback.Top, ref adjusted);
        float width = NormalizeNormalizedSpan(value.Width, fallback.Width, ref adjusted);
        float height = NormalizeNormalizedSpan(value.Height, fallback.Height, ref adjusted);

        if (left + width > 1f)
        {
            width = Math.Max(0.0001f, 1f - left);
            adjusted = true;
        }

        if (top + height > 1f)
        {
            height = Math.Max(0.0001f, 1f - top);
            adjusted = true;
        }

        float dim = NormalizeNormalizedCoordinate(value.OutsideDimOpacity, fallback.OutsideDimOpacity, ref adjusted);

        if (adjusted)
            warnings.Add(RegionWarning);

        return new FocusRegionSettings
        {
            Enabled = value.Enabled,
            Left = left,
            Top = top,
            Width = width,
            Height = height,
            OutsideDimOpacity = dim,
        };
    }

    private static ContentMaskSettings NormalizeContentMask(ContentMaskSettings? value, ContentMaskSettings fallback, HashSet<string> warnings)
    {
        if (value is null)
        {
            warnings.Add(RegionWarning);
            return fallback.Clone();
        }

        bool adjusted = false;
        float left = NormalizeNormalizedCoordinate(value.Left, fallback.Left, ref adjusted);
        float top = NormalizeNormalizedCoordinate(value.Top, fallback.Top, ref adjusted);
        float width = NormalizeNormalizedSpan(value.Width, fallback.Width, ref adjusted);
        float height = NormalizeNormalizedSpan(value.Height, fallback.Height, ref adjusted);

        if (left + width > 1f)
        {
            width = Math.Max(0.0001f, 1f - left);
            adjusted = true;
        }

        if (top + height > 1f)
        {
            height = Math.Max(0.0001f, 1f - top);
            adjusted = true;
        }

        float opacity = NormalizeNormalizedCoordinate(value.Opacity, fallback.Opacity, ref adjusted);

        if (adjusted)
            warnings.Add(RegionWarning);

        return new ContentMaskSettings
        {
            Enabled = value.Enabled,
            Left = left,
            Top = top,
            Width = width,
            Height = height,
            Opacity = opacity,
        };
    }

    private static GifExportSettings NormalizeGif(GifExportSettings? value, GifExportSettings fallback, HashSet<string> warnings)
    {
        if (value is null)
        {
            warnings.Add(NumericWarning);
            return fallback.Clone();
        }

        return new GifExportSettings
        {
            Fps = NormalizeIntAtLeast(value.Fps, fallback.Fps, 1, warnings, NumericWarning),
            MaxWidth = NormalizeIntAtLeast(value.MaxWidth, fallback.MaxWidth, 1, warnings, NumericWarning),
            DitherMode = NormalizeEnum(value.DitherMode, fallback.DitherMode, warnings, EnumWarning),
            LoopForever = value.LoopForever,
        };
    }

    private static float NormalizeNormalizedCoordinate(float value, float fallback, ref bool adjusted)
    {
        if (!float.IsFinite(value))
        {
            adjusted = true;
            return fallback;
        }

        float clamped = Math.Clamp(value, 0f, 1f);
        if (Math.Abs(clamped - value) > 0.0001f)
            adjusted = true;

        return clamped;
    }

    private static float NormalizeNormalizedSpan(float value, float fallback, ref bool adjusted)
    {
        if (!float.IsFinite(value))
        {
            adjusted = true;
            return fallback;
        }

        float clamped = Math.Clamp(value, 0.0001f, 1f);
        if (Math.Abs(clamped - value) > 0.0001f)
            adjusted = true;

        return clamped;
    }
}

public sealed record ExportPresetSummary(
    string PresetId,
    string Name,
    DateTime CreatedUtc,
    DateTime UpdatedUtc);

public sealed record ExportPresetListResult(
    IReadOnlyList<ExportPresetSummary> Presets,
    IReadOnlyList<string> Warnings);
