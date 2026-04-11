using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using ScreenStudio.Core.Clock;
using ScreenStudio.Core.Encoding;
using Windows.Devices.Enumeration;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;

namespace ScreenStudio.Core.Capture;

/// <summary>
/// Captures webcam frames using WinRT MediaCapture + MediaFrameReader.
/// Frames are delivered as BGRA SoftwareBitmaps, copied to byte[], and written
/// directly to a second FFmpegEncoder instance (webcam.mp4).
///
/// Duration sync guarantee:
/// - OnFrameArrived uses the same frame-repetition (gap-fill) pattern as ScreenCaptureEngine:
///   any missed slots since the last frame are filled with the previous frame before writing
///   the new frame. This guarantees ffmpeg receives exactly (fps × duration) frames.
/// - StopAsync() fills the tail gap from the last frame to the session stop tick.
/// - StartCapturingAsync() initialises _nextFrameTicks from the shared clock so PTS=0
///   corresponds to the moment the camera pipeline is ready — which is always called
///   before _clock.Start() in RecordingSession.StartRecordingAsync().
///
/// Threading:
/// - InitializeAsync() must be called from an STA thread (UI thread).
/// - StartCapturingAsync() / StopAsync() can be called from any thread.
/// - OnFrameArrived fires on a MediaFrameReader background thread.
/// </summary>
public sealed class WebcamCapture : IDisposable
{
    private readonly HighResolutionClock _clock;

    private MediaCapture? _mediaCapture;
    private MediaFrameReader? _frameReader;
    private IVideoEncoder? _encoder;

    // Frame dimensions
    private int _width;
    private int _height;

    // Frame-timing state (mirrors ScreenCaptureEngine pattern)
    private long _nextFrameTicks;          // next expected frame start, in Stopwatch ticks
    private long _frameInterval;           // Stopwatch ticks per frame = Frequency / fps
    private int  _targetFps;
    private byte[]? _lastEncodedPixels;   // last written frame — used for gap-fill

    private volatile bool _isCapturing;
    private bool _initialized;

    public int Width  => _width;
    public int Height => _height;

    /// <summary>Ticks of the shared clock when the first webcam frame was written.</summary>
    public long StartOffsetTicks { get; private set; }

    public WebcamCapture(HighResolutionClock clock) => _clock = clock;

    // ── Static enumeration ────────────────────────────────────────────────────

    /// <summary>
    /// Returns all available video capture devices. Can be called from any thread.
    /// Call once on startup to populate the camera selector ComboBox.
    /// </summary>
    public static async Task<IReadOnlyList<CameraDeviceInfo>> GetAvailableCamerasAsync()
    {
        // DeviceClass.VideoCapture works at net9.0-windows10.0.19041.0 TFM
        // (MediaCapture.GetVideoCaptureDeviceSelector() requires a higher WinUI SDK surface)
        var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
        return devices
            .Select(d => new CameraDeviceInfo(d.Id, d.Name))
            .ToList();
    }

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Opens the camera device and creates the frame reader.
    /// Does NOT start frame delivery yet. Call from RecordingSession.InitializeAsync().
    /// MUST be called from an STA thread (UI thread).
    /// Throws UnauthorizedAccessException if camera access is denied.
    /// </summary>
    public async Task InitializeAsync(
        string deviceId, string outputPath,
        int targetFps = 30, int bitrateBps = 3_000_000)
    {
        _targetFps     = targetFps;
        _frameInterval = HighResolutionClock.Frequency / targetFps;

        _mediaCapture = new MediaCapture();

        await _mediaCapture.InitializeAsync(new MediaCaptureInitializationSettings
        {
            VideoDeviceId          = deviceId,
            SharingMode            = MediaCaptureSharingMode.ExclusiveControl,
            MemoryPreference       = MediaCaptureMemoryPreference.Cpu,
            StreamingCaptureMode   = StreamingCaptureMode.Video,
        });

        // Find the Color video frame source
        var colorSource = _mediaCapture.FrameSources.Values
            .FirstOrDefault(s => s.Info.SourceKind == MediaFrameSourceKind.Color)
            ?? throw new InvalidOperationException(
                "Selected camera has no Color frame source.");

        // Negotiate resolution — prefer 640×480, fall back to native
        await TrySetFormatAsync(colorSource, 640, 480, targetFps);

        _width  = (int)colorSource.CurrentFormat.VideoFormat.Width;
        _height = (int)colorSource.CurrentFormat.VideoFormat.Height;

        // Request BGRA directly — driver converts from native NV12/YUY2
        _frameReader = await _mediaCapture.CreateFrameReaderAsync(
            colorSource,
            MediaEncodingSubtypes.Bgra8);

        // Initialize encoder (second ffmpeg process — NOT started yet)
        _encoder = new FFmpegEncoder();
        _encoder.Initialize(outputPath, _width, _height, targetFps, bitrateBps);

        _initialized = true;
    }

    /// <summary>
    /// Starts frame delivery and encoding.
    /// Call from RecordingSession.StartRecordingAsync() BEFORE _clock.Start()
    /// so that _nextFrameTicks = 0 when the clock begins, giving perfect PTS=0 alignment.
    /// </summary>
    public async Task StartCapturingAsync()
    {
        if (!_initialized || _isCapturing) return;

        _frameReader!.FrameArrived += OnFrameArrived;
        await _frameReader.StartAsync();

        // Anchor frame timing to the current clock position.
        // If called before _clock.Start(), ElapsedTicks == 0 → _nextFrameTicks == 0.
        // If called after  _clock.Start(), ElapsedTicks > 0  → offset is captured here.
        _nextFrameTicks = _clock.ElapsedTicks;

        _isCapturing = true;
    }

    /// <summary>
    /// Stops frame delivery, fills the tail gap, and finalizes webcam.mp4.
    /// Must be awaited before the session folder is closed.
    /// </summary>
    public async Task StopAsync()
    {
        if (!_isCapturing) return;
        _isCapturing = false;

        _frameReader!.FrameArrived -= OnFrameArrived;
        await _frameReader.StopAsync();

        // ── Tail-fill: fill gap from last written frame to session stop ────────
        // Without this, the last N seconds of the session are missing from webcam.mp4
        // whenever the camera doesn't deliver frames right up to the stop instant.
        if (_lastEncodedPixels != null && _nextFrameTicks > 0)
        {
            long stopTicks  = _clock.ElapsedTicks;
            int  tailSlots  = (int)((stopTicks - _nextFrameTicks) / _frameInterval);
            int  maxTail    = _targetFps * 5;  // safety cap: 5 seconds of repeated frames
            tailSlots = Math.Min(tailSlots, maxTail);

            for (int i = 0; i < tailSlots; i++)
            {
                long pts = _clock.ToMFTimestamp(
                    _nextFrameTicks + (long)(i * _frameInterval));
                _encoder!.WriteFrame(new FrameData(_lastEncodedPixels, pts, _width, _height));
            }
        }

        _encoder?.FinalizeFile();
    }

    // ── Frame callback ────────────────────────────────────────────────────────

    private void OnFrameArrived(MediaFrameReader sender, MediaFrameArrivedEventArgs _)
    {
        if (!_isCapturing) return;

        using var frame = sender.TryAcquireLatestFrame();
        var bmp = frame?.VideoMediaFrame?.SoftwareBitmap;
        if (bmp == null) return;

        long currentTicks = _clock.ElapsedTicks;

        // Track start offset on first frame
        if (StartOffsetTicks == 0)
            StartOffsetTicks = currentTicks;

        // BGRA byte copy (no unsafe code needed)
        int byteCount = _width * _height * 4;
        byte[] pixels = new byte[byteCount];
        bmp.CopyToBuffer(pixels.AsBuffer());

        // ── Gap-fill: insert repeated frames for any missed slots ────────────
        // MediaFrameReader fires based on hardware delivery — not on a perfect clock.
        // GC pauses, CPU contention, or driver hiccups can cause callbacks to arrive
        // late. We fill those skipped PTS slots with the previous frame so ffmpeg
        // receives exactly (fps × session_duration) frames and produces the correct
        // duration, matching screen.mp4.
        int missedSlots = (int)((currentTicks - _nextFrameTicks) / _frameInterval);
        missedSlots = Math.Min(missedSlots, _targetFps); // cap gap-fill at 1 second

        if (missedSlots > 0 && _lastEncodedPixels != null)
        {
            for (int i = 0; i < missedSlots; i++)
            {
                long missedPts = _clock.ToMFTimestamp(
                    _nextFrameTicks + (long)(i * _frameInterval));
                _encoder!.WriteFrame(new FrameData(_lastEncodedPixels, missedPts, _width, _height));
            }
        }

        long pts = _clock.ToMFTimestamp(
            _nextFrameTicks + (long)(missedSlots * _frameInterval));
        _encoder!.WriteFrame(new FrameData(pixels, pts, _width, _height));

        _lastEncodedPixels = pixels;
        _nextFrameTicks   += (long)((missedSlots + 1) * _frameInterval);
    }

    // ── Format negotiation ────────────────────────────────────────────────────

    private static async Task TrySetFormatAsync(
        MediaFrameSource source, int preferredWidth, int preferredHeight, int preferredFps)
    {
        var best = source.SupportedFormats
            .Where(f => f.VideoFormat != null &&
                        (string.Equals(f.Subtype, MediaEncodingSubtypes.Nv12,
                            StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(f.Subtype, MediaEncodingSubtypes.Yuy2,
                            StringComparison.OrdinalIgnoreCase)))
            .OrderBy(f => Math.Abs((int)f.VideoFormat.Width  - preferredWidth)
                        + Math.Abs((int)f.VideoFormat.Height - preferredHeight))
            .ThenBy(f => Math.Abs((int)(f.FrameRate.Numerator / f.FrameRate.Denominator) - preferredFps))
            .FirstOrDefault();

        if (best != null)
        {
            try { await source.SetFormatAsync(best); }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[WebcamCapture] SetFormatAsync failed (using driver default): {ex.Message}");
            }
        }
    }

    public void Dispose()
    {
        _frameReader?.Dispose();
        _mediaCapture?.Dispose();
        _encoder?.Dispose();
    }
}
