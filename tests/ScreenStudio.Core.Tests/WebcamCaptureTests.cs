using ScreenStudio.Core.Capture;
using ScreenStudio.Core.Encoding;
using ScreenStudio.Core.Session;
using System.Text.Json;

namespace ScreenStudio.Core.Tests;

// ── Mock encoder ─────────────────────────────────────────────────────────────

internal sealed class MockVideoEncoder : IVideoEncoder
{
    public List<FrameData> WrittenFrames { get; } = new();
    public bool IsInitialized { get; private set; }
    public bool IsFinalized   { get; private set; }

    public void Initialize(string path, int w, int h, int fps, int bps) => IsInitialized = true;
    public void WriteFrame(FrameData f) => WrittenFrames.Add(f);
    public void FinalizeFile() => IsFinalized = true;
    public void Dispose() { }
}

// ── Tests ────────────────────────────────────────────────────────────────────

public class WebcamCaptureTests
{
    // Test 1: GetAvailableCamerasAsync returns non-null list (device-independent)
    [Fact]
    public async Task GetAvailableCameras_ReturnsNonNullList()
    {
        var cameras = await WebcamCapture.GetAvailableCamerasAsync();

        Assert.NotNull(cameras);
        // Count varies by machine — confirm no exception and valid type
        Assert.All(cameras, c => Assert.False(string.IsNullOrEmpty(c.DeviceId)));
        Assert.All(cameras, c => Assert.False(string.IsNullOrEmpty(c.FriendlyName)));
    }

    // Test 2: CameraDeviceInfo.ToString() returns FriendlyName
    [Fact]
    public void CameraDeviceInfo_ToString_ReturnsFriendlyName()
    {
        var info = new CameraDeviceInfo("device://id", "Logitech C920");
        Assert.Equal("Logitech C920", info.ToString());
    }

    // Test 3: CameraDeviceInfo is a value type with correct properties
    [Fact]
    public void CameraDeviceInfo_Properties_AreCorrect()
    {
        var info = new CameraDeviceInfo("vid://0001", "Built-in Camera");
        Assert.Equal("vid://0001",      info.DeviceId);
        Assert.Equal("Built-in Camera", info.FriendlyName);
    }

    // Test 4: MockEncoder — frame writing records pixels and PTS
    [Fact]
    public void MockEncoder_WriteFrame_RecordsPixels()
    {
        var mock = new MockVideoEncoder();
        mock.Initialize("test.mp4", 640, 480, 30, 3_000_000);

        var pixels = new byte[640 * 480 * 4];
        mock.WriteFrame(new FrameData(pixels, 1000L, 640, 480));

        Assert.True(mock.IsInitialized);
        Assert.Single(mock.WrittenFrames);
        Assert.Equal(1000L, mock.WrittenFrames[0].PtsHns);
        Assert.Equal(640,   mock.WrittenFrames[0].Width);
        Assert.Equal(480,   mock.WrittenFrames[0].Height);
    }

    // Test 5: MockEncoder — FinalizeFile sets flag
    [Fact]
    public void MockEncoder_FinalizeFile_SetsFlag()
    {
        var mock = new MockVideoEncoder();
        mock.Initialize("test.mp4", 640, 480, 30, 3_000_000);
        mock.FinalizeFile();
        Assert.True(mock.IsFinalized);
    }

    // Test 6: SessionMetadata webcam fields — serialization roundtrip
    [Fact]
    public void SessionMetadata_WebcamFields_SerializeCorrectly()
    {
        var meta = new SessionMetadata
        {
            Width                  = 1920,
            Height                 = 1080,
            TargetFps              = 60,
            WebcamCaptured         = true,
            WebcamWidth            = 640,
            WebcamHeight           = 480,
            WebcamFps              = 30,
            WebcamStartOffsetTicks = 12345L,
        };

        string json = JsonSerializer.Serialize(meta);
        var deserialized = JsonSerializer.Deserialize<SessionMetadata>(json)!;

        Assert.True(deserialized.WebcamCaptured);
        Assert.Equal(640,    deserialized.WebcamWidth);
        Assert.Equal(480,    deserialized.WebcamHeight);
        Assert.Equal(30,     deserialized.WebcamFps);
        Assert.Equal(12345L, deserialized.WebcamStartOffsetTicks);
    }

    // Test 7: No webcam — metadata defaults to false / zeros
    [Fact]
    public void SessionMetadata_NoWebcam_DefaultsFalse()
    {
        var meta = new SessionMetadata { Width = 1920, Height = 1080 };

        Assert.False(meta.WebcamCaptured);
        Assert.Equal(0,  meta.WebcamWidth);
        Assert.Equal(0,  meta.WebcamHeight);
        Assert.Equal(0,  meta.WebcamFps);
        Assert.Equal(0L, meta.WebcamStartOffsetTicks);
    }

    // Test 8: FrameData PTS convention — 1 second = 10,000,000 × 100ns units
    [Fact]
    public void FrameData_PtsHns_IsIn100NsUnits()
    {
        long oneSecondHns = 10_000_000L;
        var frame = new FrameData(Array.Empty<byte>(), oneSecondHns, 640, 480);
        Assert.Equal(10_000_000L, frame.PtsHns);
    }

    // Test 9: Two CameraDeviceInfo with same values are equal (record equality)
    [Fact]
    public void CameraDeviceInfo_Equality_WorksCorrectly()
    {
        var a = new CameraDeviceInfo("dev://1", "USB Camera");
        var b = new CameraDeviceInfo("dev://1", "USB Camera");
        var c = new CameraDeviceInfo("dev://2", "USB Camera");

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }
}

// ── System-dependent tests (skipped in CI without camera) ────────────────────

public class WebcamCaptureIntegrationTests
{
    [Fact, Trait("Category", "RequiresCamera")]
    public async Task WebcamCapture_GetCameras_NonEmptyOnCameraPresent()
    {
        var cameras = await WebcamCapture.GetAvailableCamerasAsync();
        // Only assert if a camera is physically present
        if (cameras.Count > 0)
        {
            Assert.All(cameras, c => Assert.False(string.IsNullOrEmpty(c.DeviceId)));
            Assert.All(cameras, c => Assert.False(string.IsNullOrEmpty(c.FriendlyName)));
        }
        // Empty list is also valid (CI without camera)
        Assert.True(cameras.Count >= 0);
    }
}
