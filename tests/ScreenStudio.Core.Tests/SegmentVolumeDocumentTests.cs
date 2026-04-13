using ScreenStudio.Core.Editing;

namespace ScreenStudio.Core.Tests;

public sealed class SegmentVolumeDocumentTests
{
    [Fact]
    public void LoadOrDefault_MissingFile_ReturnsEmptyUnityDocument()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var document = SegmentVolumeDocument.LoadOrDefault(tempDir, 10_000, 8_000);

            Assert.Equal(SegmentVolumeDocument.CurrentSchemaVersion, document.SchemaVersion);
            Assert.Equal(10_000, document.SourceDurationMs);
            Assert.Equal(8_000, document.EditedDurationMs);
            Assert.Empty(document.Ranges);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SaveAndLoad_RoundTripsNormalizedRanges()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var document = new SegmentVolumeDocument
            {
                SourceDurationMs = 12_000,
                EditedDurationMs = 9_000,
                Ranges =
                [
                    new SegmentVolumeRange { Id = " later ", EditedStartMs = 4_000, EditedEndMs = 6_000, Enabled = true, Gain = 1.5 },
                    new SegmentVolumeRange { Id = "", EditedStartMs = 1_000, EditedEndMs = 3_000, Enabled = false, Gain = 2.5 },
                ],
            };

            document.Save(tempDir);
            var reloaded = SegmentVolumeDocument.Load(SegmentVolumeDocument.GetPath(tempDir));

            Assert.Equal(2, reloaded.Ranges.Count);
            Assert.Equal(1_000, reloaded.Ranges[0].EditedStartMs);
            Assert.Equal(3_000, reloaded.Ranges[0].EditedEndMs);
            Assert.False(reloaded.Ranges[0].Enabled);
            Assert.Equal(2.0, reloaded.Ranges[0].Gain, 3);
            Assert.False(string.IsNullOrWhiteSpace(reloaded.Ranges[0].Id));
            Assert.Equal("later", reloaded.Ranges[1].Id);
            Assert.Equal(4_000, reloaded.Ranges[1].EditedStartMs);
            Assert.Equal(6_000, reloaded.Ranges[1].EditedEndMs);
            Assert.True(reloaded.Ranges[1].Enabled);
            Assert.Equal(1.5, reloaded.Ranges[1].Gain, 3);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Normalize_UsesSourceDurationWhenEditedDurationIsZero()
    {
        var document = new SegmentVolumeDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 0,
        };

        var normalized = SegmentVolumeValidator.Normalize(document);

        Assert.Equal(10_000, normalized.EditedDurationMs, 3);
    }

    [Fact]
    public void Normalize_ClampsGainAndEditedBounds()
    {
        var document = new SegmentVolumeDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 5_000,
            Ranges =
            [
                new SegmentVolumeRange { Id = "boost", EditedStartMs = -250, EditedEndMs = 5_500, Enabled = true, Gain = 3.0 },
                new SegmentVolumeRange { Id = "mute", EditedStartMs = 1_000, EditedEndMs = 2_000, Enabled = false, Gain = -1.0 },
            ],
        };

        var normalized = SegmentVolumeValidator.Normalize(document);

        Assert.Equal(0, normalized.Ranges[0].EditedStartMs, 3);
        Assert.Equal(5_000, normalized.Ranges[0].EditedEndMs, 3);
        Assert.Equal(2.0, normalized.Ranges[0].Gain, 3);
        Assert.Equal(0.0, normalized.Ranges[1].Gain, 3);
    }

    [Fact]
    public void Normalize_RejectsOverlappingEnabledRanges()
    {
        var document = new SegmentVolumeDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 5_000,
            Ranges =
            [
                new SegmentVolumeRange { Id = "a", EditedStartMs = 1_000, EditedEndMs = 3_000, Enabled = true, Gain = 0.75 },
                new SegmentVolumeRange { Id = "b", EditedStartMs = 2_000, EditedEndMs = 4_000, Enabled = true, Gain = 1.25 },
            ],
        };

        Assert.Throws<InvalidDataException>(() => SegmentVolumeValidator.Normalize(document));
    }
}
