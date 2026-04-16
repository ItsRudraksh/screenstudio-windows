namespace ScreenStudio.Core.Session;

/// <summary>
/// Metadata written to session_metadata.json at the end of every recording session.
/// All tick values use the HighResolutionClock (Stopwatch) frequency stored in ClockFrequency.
/// </summary>
public sealed class SessionMetadata
{
    public int Width                       { get; init; }
    public int Height                      { get; init; }
    public int TargetFps                   { get; init; }
    public int TotalFrames                 { get; init; }
    public int DroppedFrames               { get; init; }
    public double DurationMs               { get; init; }
    public DateTime StartTimeUtc           { get; init; }
    public long SystemAudioStartOffsetTicks { get; init; }
    public long MicAudioStartOffsetTicks   { get; init; }
    public long ClockFrequency             { get; init; }

    /// <summary>True if system audio was successfully captured.</summary>
    public bool SystemAudioCaptured        { get; init; }

    /// <summary>True if microphone audio was successfully captured.</summary>
    public bool MicAudioCaptured           { get; init; }

    /// <summary>True when the primary imported video contains an embedded audio stream.</summary>
    public bool ImportedPrimaryAudioAvailable { get; init; }

    /// <summary>True if keyboard events were captured during the session.</summary>
    public bool KeyboardEventsCaptured     { get; init; }

    /// <summary>
    /// True if keyboard telemetry includes full typing activity suitable for typing-burst analysis.
    /// Older sessions deserialize this as false and should not surface 11A suggestions.
    /// </summary>
    public bool KeyboardTypingTelemetryCaptured { get; init; }

    /// <summary>True if webcam was captured during the session.</summary>
    public bool WebcamCaptured             { get; init; }

    /// <summary>Webcam frame width in pixels (0 if not captured).</summary>
    public int  WebcamWidth                { get; init; }

    /// <summary>Webcam frame height in pixels (0 if not captured).</summary>
    public int  WebcamHeight               { get; init; }

    /// <summary>Webcam target FPS (0 if not captured).</summary>
    public int  WebcamFps                  { get; init; }

    /// <summary>
    /// Clock ticks when the first webcam frame was written.
    /// Used by the export compositor to account for any warmup offset.
    /// </summary>
    public long WebcamStartOffsetTicks     { get; init; }
}
