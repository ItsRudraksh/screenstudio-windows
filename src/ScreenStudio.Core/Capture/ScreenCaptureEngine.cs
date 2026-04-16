using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ScreenStudio.Core.Clock;
using ScreenStudio.Core.Interop;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Foundation.Metadata;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace ScreenStudio.Core.Capture;

/// <summary>
/// Manages a Windows Graphics Capture session: initializes a D3D11 device,
/// creates a frame pool, reads GPU frames into CPU memory, and feeds them into
/// the encoder queue. IsCursorCaptureEnabled is always false — cursor is handled
/// separately by CursorTracker.
/// </summary>
public sealed class ScreenCaptureEngine : IDisposable
{
    private readonly record struct CaptureRegion(int Left, int Top, int Width, int Height);

    // D3D11 resources
    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private IDirect3DDevice? _winrtDevice;
    private ID3D11Texture2D? _stagingTexture;

    // WGC resources
    private Direct3D11CaptureFramePool? _framePool;
    private GraphicsCaptureSession? _session;

    // Owned dependencies
    private readonly HighResolutionClock _clock;
    private readonly BlockingCollection<FrameData> _frameQueue;
    private readonly int _targetFps;

    // Frame timing state ("last frame wins" gating)
    private long _nextFrameTicks;
    private readonly long _frameInterval;     // in Stopwatch ticks

    // Preview-only stopwatch used before recording starts
    // (the shared _clock hasn't been started yet during preview)
    private readonly Stopwatch _previewStopwatch = new();

    // When false: capture runs for preview only — frames are NOT enqueued for encoding.
    // When true:  frames are enqueued AND the shared clock drives PTS.
    private volatile bool _isEncoding;

    // Last encoded pixel buffer — reused to fill gaps (frame repetition)
    // Access is single-threaded (WGC FrameArrived fires serially).
    private byte[]? _lastEncodedPixels;

    // Maximum repeated frames to insert for a single gap (caps at 1 second = targetFps frames)
    private int _maxRepeatFrames;

    // Counters (Interlocked)
    private int _frameCount;
    private int _droppedFrames;

    private CaptureRegion? _captureRegion;

    public int FrameCount  => _frameCount;
    public int DroppedFrames => _droppedFrames;
    public SizeInt32 CaptureSize { get; private set; }
    public SizeInt32 SourceSize { get; private set; }

    /// <summary>Fires every 2nd frame with (pixels, width, height) for UI preview.</summary>
    public event Action<byte[], int, int>? PreviewFrameReady;

    public ScreenCaptureEngine(
        HighResolutionClock clock,
        BlockingCollection<FrameData> frameQueue,
        int targetFps = 60)
    {
        _clock = clock;
        _frameQueue = frameQueue;
        _targetFps = targetFps;
        _frameInterval = Stopwatch.Frequency / targetFps;
        _maxRepeatFrames = targetFps;   // cap gap-fill at 1 second
    }

    public void Initialize(GraphicsCaptureItem item)
    {
        // 1. Create hardware D3D11 device with BGRA support (required for WGC)
        D3D11.D3D11CreateDevice(
            adapter: null,
            DriverType.Hardware,
            DeviceCreationFlags.BgraSupport,
            new[] { FeatureLevel.Level_11_0 },
            out _device!,
            out _context!);

        // 2. Bridge Vortice device → WinRT IDirect3DDevice
        _winrtDevice = Direct3DInterop.CreateWinRTDevice(_device);

        // 3. Record capture size and create free-threaded frame pool
        //    (free-threaded = FrameArrived fires on a background thread, no DispatcherQueue needed)
        SourceSize = item.Size;
        CaptureSize = item.Size;
        _framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
            _winrtDevice,
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            2,          // 2-buffer pool is sufficient for 60fps
            item.Size);

        // 4. Create WGC session
        _session = _framePool.CreateCaptureSession(item);
        _session.IsCursorCaptureEnabled = false;    // CRITICAL: cursor handled separately

        // 5. Suppress yellow capture border (Win11 22000+ only).
        //    Use reflection to set IsBorderRequired — the property only exists in SDK 22000+
        //    and dynamic dispatch fails on CsWinRT-projected types.
        if (ApiInformation.IsPropertyPresent(
            "Windows.Graphics.Capture.GraphicsCaptureSession",
            "IsBorderRequired"))
        {
            try
            {
                _session!.GetType()
                    .GetProperty("IsBorderRequired")?
                    .SetValue(_session, false);
            }
            catch { /* not critical — yellow border shown on older builds */ }
        }

        // 6. Create one reusable CPU-readable staging texture
        RecreateStagingTexture(item.Size.Width, item.Size.Height);

        // 7. Subscribe to frame events
        _framePool.FrameArrived += OnFrameArrived;
    }

    public void ConfigureCaptureRegion(int left, int top, int width, int height)
    {
        _captureRegion = new CaptureRegion(left, top, width, height);

        if (_captureRegion is CaptureRegion captureRegion)
        {
            if (captureRegion.Left < 0
                || captureRegion.Top < 0
                || captureRegion.Width <= 0
                || captureRegion.Height <= 0
                || captureRegion.Left + captureRegion.Width > SourceSize.Width
                || captureRegion.Top + captureRegion.Height > SourceSize.Height)
            {
                throw new InvalidOperationException("Configured capture region must fit within the source display bounds.");
            }

            CaptureSize = new SizeInt32
            {
                Width = captureRegion.Width,
                Height = captureRegion.Height,
            };
        }
        _lastEncodedPixels = null;
        RecreateStagingTexture(SourceSize.Width, SourceSize.Height);
    }

    public void ClearCaptureRegion()
    {
        _captureRegion = null;
        CaptureSize = SourceSize;
        _lastEncodedPixels = null;
        RecreateStagingTexture(SourceSize.Width, SourceSize.Height);
    }

    /// <summary>
    /// Starts WGC capture in preview-only mode. Frames flow to PreviewFrameReady
    /// but are NOT enqueued for encoding. Call from RecordingSession.Initialize().
    /// </summary>
    public void StartPreview()
    {
        _previewStopwatch.Restart();
        _isEncoding = false;
        _nextFrameTicks = 0;   // gate: preview always uses previewStopwatch ticks
        _session!.StartCapture();
    }

    /// <summary>
    /// Transitions from preview-only to full encoding mode.
    /// Resets PTS so the first encoded frame has timestamp 0.
    /// Call from RecordingSession.StartRecording(), AFTER _clock.Start().
    /// </summary>
    public void BeginEncoding()
    {
        ResetEncodingCounters();

        // Synchronise next-frame target to the now-running shared clock
        _nextFrameTicks = _clock.ElapsedTicks;
        _isEncoding = true;   // volatile write — encoder thread sees this immediately
    }

    /// <summary>Legacy entry point — starts capture AND encoding together (kept for compatibility).</summary>
    public void StartCapture()
    {
        ResetEncodingCounters();
        _isEncoding = true;
        _nextFrameTicks = _clock.ElapsedTicks;
        _session!.StartCapture();
    }

    private void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
    {
        using var frame = sender.TryGetNextFrame();
        if (frame is null) return;

        // During preview (before recording), gate on the preview stopwatch.
        // During encoding, gate on the shared clock so PTS is accurate.
        long currentTicks = _isEncoding
            ? _clock.ElapsedTicks
            : _previewStopwatch.ElapsedTicks;

        if (currentTicks < _nextFrameTicks)
        {
            // Only count as "dropped" when we're actually recording
            if (_isEncoding) Interlocked.Increment(ref _droppedFrames);
            return;
        }

        // Extract ID3D11Texture2D from WinRT surface
        using var texture = SurfaceInterop.GetTextureFromSurface(frame.Surface);

        // GPU → staging texture copy (staging has CpuAccessFlags.Read)
        _context!.CopyResource(_stagingTexture!, texture);

        // Map staging texture into CPU-accessible memory
        var mapped = _context.Map(_stagingTexture!, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            CaptureRegion? captureRegion = _captureRegion;
            int width = captureRegion?.Width ?? SourceSize.Width;
            int height = captureRegion?.Height ?? SourceSize.Height;
            int stride = width * 4;         // 4 bytes per BGRA pixel
            byte[] pixels = new byte[stride * height];

            if (captureRegion is CaptureRegion region)
            {
                int sourceOffsetX = region.Left * 4;
                int sourceOffsetY = region.Top;

                // Copy only the selected region into the encoded frame buffer.
                for (int row = 0; row < height; row++)
                {
                    IntPtr srcRow = IntPtr.Add(
                        mapped.DataPointer,
                        (sourceOffsetY + row) * (int)mapped.RowPitch + sourceOffsetX);
                    Marshal.Copy(srcRow, pixels, row * stride, stride);
                }
            }
            else
            {
                // Copy row-by-row to handle RowPitch potentially being wider than width*bpp
                for (int row = 0; row < height; row++)
                {
                    IntPtr srcRow = IntPtr.Add(mapped.DataPointer, row * (int)mapped.RowPitch);
                    Marshal.Copy(srcRow, pixels, row * stride, stride);
                }
            }

            // Only enqueue for encoding when recording is active
            if (_isEncoding)
            {
                // ── Frame repetition: fill any gap since the last encoded frame ──────
                // WGC FrameArrived fires when the GPU compositor is ready, not on a
                // metered clock. If it fires late, currentTicks > _nextFrameTicks by
                // more than one interval. We fill those slots with the last known frame
                // so the output MP4 is exactly `session_duration` long.
                int missedSlots = (int)((currentTicks - _nextFrameTicks) / _frameInterval);
                missedSlots = Math.Min(missedSlots, _maxRepeatFrames); // safety cap

                if (missedSlots > 0 && _lastEncodedPixels is not null)
                {
                    for (int i = 0; i < missedSlots; i++)
                    {
                        long missedPts = _clock.ToMFTimestamp(
                            _nextFrameTicks + (long)(i * _frameInterval));
                        // Blocking Add — back-pressures WGC rather than losing frames
                        _frameQueue.Add(new FrameData(
                            _lastEncodedPixels, missedPts, width, height));
                    }
                }

                long pts = _clock.ToMFTimestamp(
                    _nextFrameTicks + (long)(missedSlots * _frameInterval));
                _frameQueue.Add(new FrameData(pixels, pts, width, height));

                _lastEncodedPixels = pixels;    // keep reference for gap-fill
                _nextFrameTicks += (long)((missedSlots + 1) * _frameInterval);
                Interlocked.Add(ref _frameCount, missedSlots + 1);
            }
            else
            {
                _nextFrameTicks += _frameInterval;
                Interlocked.Increment(ref _frameCount);
            }

            // Fire preview every 2nd WGC delivery, regardless of encoding state
            if (_frameCount % 2 == 0)
                PreviewFrameReady?.Invoke(pixels, width, height);
        }
        finally
        {
            _context.Unmap(_stagingTexture!, 0);
        }
    }

    public void StopCapture()
    {
        if (_framePool is not null)
            _framePool.FrameArrived -= OnFrameArrived;

        _session?.Dispose();
        _framePool?.Dispose();
        _session = null;
        _framePool = null;
    }

    public void Dispose()
    {
        StopCapture();
        _stagingTexture?.Dispose();
        _context?.Dispose();
        _device?.Dispose();
        _winrtDevice?.Dispose();
    }

    private void ResetEncodingCounters()
    {
        Interlocked.Exchange(ref _frameCount, 0);
        Interlocked.Exchange(ref _droppedFrames, 0);
        _lastEncodedPixels = null;
    }

    private void RecreateStagingTexture(int width, int height)
    {
        _stagingTexture?.Dispose();
        _stagingTexture = _device!.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            BindFlags = BindFlags.None,
            CPUAccessFlags = CpuAccessFlags.Read,
            MiscFlags = ResourceOptionFlags.None,
        });
    }
}
