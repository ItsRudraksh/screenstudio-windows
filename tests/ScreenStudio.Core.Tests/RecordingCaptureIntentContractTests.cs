using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public sealed class RecordingCaptureIntentContractTests
{
    [Fact]
    public void ToRecordingRegionContract_NormalizesOddBoundsToEncoderSafeEvenSize()
    {
        var intent = new RecordingCaptureIntentContract
        {
            TargetDisplayName = "Display 1",
            TargetDisplayPixelWidth = 1920,
            TargetDisplayPixelHeight = 1080,
            TargetDisplayScalePercent = 100,
            TargetDisplayVirtualLeft = 0,
            TargetDisplayVirtualTop = 0,
            PixelLeft = 101,
            PixelTop = 51,
            PixelWidth = 301,
            PixelHeight = 201,
            NormalizedLeft = 101d / 1920d,
            NormalizedTop = 51d / 1080d,
            NormalizedWidth = 301d / 1920d,
            NormalizedHeight = 201d / 1080d,
        };

        RecordingRegionContract region = intent.ToRecordingRegionContract("Display 1", 1920, 1080);

        Assert.Equal(101, region.Left);
        Assert.Equal(51, region.Top);
        Assert.Equal(302, region.Width);
        Assert.Equal(202, region.Height);
    }

    [Fact]
    public void ToRecordingRegionContract_NormalizesEdgeBoundedOddSizeByExpandingInward()
    {
        var intent = new RecordingCaptureIntentContract
        {
            TargetDisplayName = "Display 1",
            TargetDisplayPixelWidth = 1920,
            TargetDisplayPixelHeight = 1080,
            TargetDisplayScalePercent = 100,
            TargetDisplayVirtualLeft = 0,
            TargetDisplayVirtualTop = 0,
            PixelLeft = 1619,
            PixelTop = 879,
            PixelWidth = 301,
            PixelHeight = 201,
            NormalizedLeft = 1619d / 1920d,
            NormalizedTop = 879d / 1080d,
            NormalizedWidth = 301d / 1920d,
            NormalizedHeight = 201d / 1080d,
        };

        RecordingRegionContract region = intent.ToRecordingRegionContract("Display 1", 1920, 1080);

        Assert.Equal(1618, region.Left);
        Assert.Equal(878, region.Top);
        Assert.Equal(302, region.Width);
        Assert.Equal(202, region.Height);
    }
}
