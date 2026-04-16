namespace ScreenStudio.Core.Models;

public sealed class ExportSettings
{
    public ExportSettings()
    {
        Gif = new GifExportSettings();
        CropRegion = new CropRegionSettings();
        FocusRegion = new FocusRegionSettings();
        ContentMask = new ContentMaskSettings();
    }

    // ── Background ──
    // Default: dark blue-to-navy gradient. Solid color looks flat; gradient looks premium.
    public BackgroundKind BackgroundKind { get; set; } = BackgroundKind.ColorOrGradient;
    public uint BackgroundColor { get; set; } = 0xFF1A1A2E;           // start color (dark blue)
    public uint BackgroundGradientEndColor { get; set; } = 0xFF16213E; // end color (navy)
    public bool UseGradientBackground { get; set; } = true;           // false → solid BackgroundColor
    public string? BackgroundImagePath { get; set; }
    public BackgroundImageFitMode BackgroundImageFitMode { get; set; } = BackgroundImageFitMode.Fill;

    // ── Screen frame ──
    // Padding=80: 40px clips the 40px shadow blur radius; 80px gives proper breathing room.
    public int Padding { get; set; } = 80;                            // px from canvas edge on each side
    public float CornerRadius { get; set; } = 12f;                    // rounded corner radius
    public float ShadowBlurRadius { get; set; } = 40f;
    public float ShadowOffsetX { get; set; } = 0f;
    public float ShadowOffsetY { get; set; } = 8f;
    public float ShadowOpacity { get; set; } = 0.6f;                  // 0.0 – 1.0

    // ── Cursor ──
    public bool CursorSmoothingEnabled { get; set; } = true;
    public float CursorSmoothingTension { get; set; } = 0.5f;        // 0.0=linear, 1.0=very smooth
    public float CursorScale { get; set; } = 1.0f;
    public bool CursorIdleHideEnabled { get; set; } = true;
    public int CursorIdleDelayMs { get; set; } = 1200;
    public int CursorIdleFadeOutMs { get; set; } = 180;
    public int CursorIdleFadeInMs { get; set; } = 120;
    public string? CustomCursorImagePath { get; set; }
    public CustomCursorHotspotMode CustomCursorHotspot { get; set; } = CustomCursorHotspotMode.TopLeft;

    // ── Zoom ──
    public bool ZoomEnabled { get; set; } = true;
    public float ZoomLevel { get; set; } = 1.5f;                      // 1.5× = 50% closer
    public int ZoomHoldDurationMs { get; set; } = 800;
    public int ZoomTransitionDurationMs { get; set; } = 400;
    public ZoomAnimationStyle ZoomAnimationStyle { get; set; } = ZoomAnimationStyle.Smooth;
    public ZoomAnimationSpeedPreset ZoomAnimationSpeedPreset { get; set; } = ZoomAnimationSpeedPreset.Balanced;
    public CropRegionSettings CropRegion { get; set; }
    public FocusRegionSettings FocusRegion { get; set; }
    public ContentMaskSettings ContentMask { get; set; }

    // ── Motion blur (Phase 3) ──
    public bool MotionBlurEnabled { get; set; } = false;
    public MotionBlurMode MotionBlurMode { get; set; } = MotionBlurMode.Uniform;
    public float MotionBlurIntensity { get; set; } = 0.5f;            // 0.0 – 1.0  (user-facing slider)
    public float MotionBlurThreshold { get; set; } = 0.003f;          // |deltaScale| below this → no blur
    public float MotionBlurMaxSigma { get; set; } = 12f;              // clamp sigma to avoid over-blur

    // ── Keyboard HUD (Phase 3b) ──
    public bool KeyboardHudEnabled { get; set; } = true;
    public int KeyboardHudDurationMs { get; set; } = 1500;             // how long HUD stays after key-up
    public uint KeyboardHudBackgroundColor { get; set; } = 0xCC222222; // semi-transparent dark
    public uint KeyboardHudTextColor { get; set; } = 0xFFFFFFFF;       // white text
    public float KeyboardHudFontSize { get; set; } = 18f;

    // ── Webcam PiP (Phase 3d) ──
    public bool           WebcamPipEnabled  { get; set; } = true;
    public WebcamShape    WebcamShape       { get; set; } = WebcamShape.Circle;
    public WebcamPosition WebcamPosition    { get; set; } = WebcamPosition.BottomLeft;
    public float          WebcamSizePercent { get; set; } = 0.20f;  // 0.10 – 0.40
    public uint           WebcamBorderColor { get; set; } = 0xFFFFFFFF;
    public float          WebcamBorderWidth { get; set; } = 3f;
    public float          WebcamCropZoom { get; set; } = 1.0f;
    public bool           WebcamReactivePipEnabled { get; set; } = true;
    public int            WebcamReactiveInfluenceMarginPx { get; set; } = 48;
    public int            WebcamReactiveMaxOffsetPx { get; set; } = 72;
    public float          WebcamReactiveMinScale { get; set; } = 0.92f;

    // ── Click indicator ──
    public bool ClickIndicatorEnabled { get; set; } = true;
    public ClickIndicatorStyle ClickIndicatorStyle { get; set; } = ClickIndicatorStyle.Ring;
    public uint ClickIndicatorColor { get; set; } = 0xFFFF6B6B;       // coral red
    public int ClickIndicatorDurationMs { get; set; } = 300;
    public float ClickIndicatorMaxRadius { get; set; } = 30f;

    // ── Audio polish (Phase 4C) ──
    public bool SystemAudioEnabled { get; set; } = true;
    public bool MicrophoneAudioEnabled { get; set; } = true;
    public float SystemAudioGain { get; set; } = 1.0f;                // 0.0 – 2.0
    public float MicrophoneAudioGain { get; set; } = 1.0f;            // 0.0 – 2.0
    public bool BackgroundMusicEnabled { get; set; } = false;
    public string? BackgroundMusicPath { get; set; }
    public float BackgroundMusicGain { get; set; } = 1.0f;            // 0.0 – 2.0
    public bool ClickSoundsEnabled { get; set; } = false;
    public float ClickSoundGain { get; set; } = 1.0f;                 // 0.0 – 2.0
    public AudioPolishMode AudioPolishMode { get; set; } = AudioPolishMode.Balanced;

    // ── Output ──
    public OutputLayoutPreset OutputLayoutPreset { get; set; } = OutputLayoutPreset.SourceDefault;
    public PlatformExportPreset PlatformExportPreset { get; set; } = PlatformExportPreset.Custom;
    public int OutputWidth { get; set; } = 0;                         // 0 = auto-derive from source + padding
    public int OutputHeight { get; set; } = 0;
    public int OutputFps { get; set; } = 0;                           // 0 = same as source
    public int OutputBitrateMbps { get; set; } = 20;
    public ExportFormat OutputFormat { get; set; } = ExportFormat.Mp4;
    public GifExportSettings Gif { get; set; }

    public ExportSettings Clone() => new()
    {
        BackgroundColor = BackgroundColor,
        BackgroundGradientEndColor = BackgroundGradientEndColor,
        UseGradientBackground = UseGradientBackground,
        BackgroundKind = BackgroundKind,
        BackgroundImagePath = BackgroundImagePath,
        BackgroundImageFitMode = BackgroundImageFitMode,
        Padding = Padding,
        CornerRadius = CornerRadius,
        ShadowBlurRadius = ShadowBlurRadius,
        ShadowOffsetX = ShadowOffsetX,
        ShadowOffsetY = ShadowOffsetY,
        ShadowOpacity = ShadowOpacity,
        CursorSmoothingEnabled = CursorSmoothingEnabled,
        CursorSmoothingTension = CursorSmoothingTension,
        CursorScale = CursorScale,
        CursorIdleHideEnabled = CursorIdleHideEnabled,
        CursorIdleDelayMs = CursorIdleDelayMs,
        CursorIdleFadeOutMs = CursorIdleFadeOutMs,
        CursorIdleFadeInMs = CursorIdleFadeInMs,
        CustomCursorImagePath = CustomCursorImagePath,
        CustomCursorHotspot = CustomCursorHotspot,
        ZoomEnabled = ZoomEnabled,
        ZoomLevel = ZoomLevel,
        ZoomHoldDurationMs = ZoomHoldDurationMs,
        ZoomTransitionDurationMs = ZoomTransitionDurationMs,
        ZoomAnimationStyle = ZoomAnimationStyle,
        ZoomAnimationSpeedPreset = ZoomAnimationSpeedPreset,
        CropRegion = CropRegion?.Clone() ?? new CropRegionSettings(),
        FocusRegion = FocusRegion?.Clone() ?? new FocusRegionSettings(),
        ContentMask = ContentMask?.Clone() ?? new ContentMaskSettings(),
        MotionBlurEnabled = MotionBlurEnabled,
        MotionBlurMode = MotionBlurMode,
        MotionBlurIntensity = MotionBlurIntensity,
        MotionBlurThreshold = MotionBlurThreshold,
        MotionBlurMaxSigma = MotionBlurMaxSigma,
        KeyboardHudEnabled = KeyboardHudEnabled,
        KeyboardHudDurationMs = KeyboardHudDurationMs,
        KeyboardHudBackgroundColor = KeyboardHudBackgroundColor,
        KeyboardHudTextColor = KeyboardHudTextColor,
        KeyboardHudFontSize = KeyboardHudFontSize,
        WebcamPipEnabled = WebcamPipEnabled,
        WebcamShape = WebcamShape,
        WebcamPosition = WebcamPosition,
        WebcamSizePercent = WebcamSizePercent,
        WebcamBorderColor = WebcamBorderColor,
        WebcamBorderWidth = WebcamBorderWidth,
        WebcamCropZoom = WebcamCropZoom,
        WebcamReactivePipEnabled = WebcamReactivePipEnabled,
        WebcamReactiveInfluenceMarginPx = WebcamReactiveInfluenceMarginPx,
        WebcamReactiveMaxOffsetPx = WebcamReactiveMaxOffsetPx,
        WebcamReactiveMinScale = WebcamReactiveMinScale,
        ClickIndicatorEnabled = ClickIndicatorEnabled,
        ClickIndicatorStyle = ClickIndicatorStyle,
        ClickIndicatorColor = ClickIndicatorColor,
        ClickIndicatorDurationMs = ClickIndicatorDurationMs,
        ClickIndicatorMaxRadius = ClickIndicatorMaxRadius,
        SystemAudioEnabled = SystemAudioEnabled,
        MicrophoneAudioEnabled = MicrophoneAudioEnabled,
        SystemAudioGain = SystemAudioGain,
        MicrophoneAudioGain = MicrophoneAudioGain,
        BackgroundMusicEnabled = BackgroundMusicEnabled,
        BackgroundMusicPath = BackgroundMusicPath,
        BackgroundMusicGain = BackgroundMusicGain,
        ClickSoundsEnabled = ClickSoundsEnabled,
        ClickSoundGain = ClickSoundGain,
        AudioPolishMode = AudioPolishMode,
        OutputLayoutPreset = OutputLayoutPreset,
        PlatformExportPreset = PlatformExportPreset,
        OutputWidth = OutputWidth,
        OutputHeight = OutputHeight,
        OutputFps = OutputFps,
        OutputBitrateMbps = OutputBitrateMbps,
        OutputFormat = OutputFormat,
        Gif = Gif?.Clone() ?? new GifExportSettings(),
    };
}

public enum ExportFormat { Mp4, Gif }

public enum BackgroundKind
{
    ColorOrGradient,
    Image,
}

public enum BackgroundImageFitMode
{
    Fill,
    Fit,
}

public enum OutputLayoutPreset
{
    SourceDefault,
    Vertical9x16,
}

public enum PlatformExportPreset
{
    Custom,
    YouTube,
    X,
    Shorts,
    Reels,
}

public enum AudioPolishMode
{
    None,
    Balanced,
    BalancedAndNormalized,
}

public enum ZoomAnimationStyle
{
    Smooth,
    Snappy,
    Instant,
}

public enum ZoomAnimationSpeedPreset
{
    Fast,
    Balanced,
    Slow,
}

public enum MotionBlurMode
{
    Uniform,
    Directional,
}

public enum ClickIndicatorStyle
{
    Ring,
    Ripple,
    Spotlight,
}

public enum CustomCursorHotspotMode
{
    TopLeft,
    Center,
}

public enum WebcamShape    { Circle, RoundedRect }
public enum WebcamPosition { BottomLeft, BottomRight, TopLeft, TopRight }
