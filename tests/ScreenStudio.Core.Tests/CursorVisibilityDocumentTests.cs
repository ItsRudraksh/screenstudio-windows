using ScreenStudio.Core.Editing;

namespace ScreenStudio.Core.Tests;

public sealed class CursorVisibilityDocumentTests
{
    [Fact]
    public void LoadOrDefault_MissingFile_ReturnsEmptyVisibleDocument()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var document = CursorVisibilityDocument.LoadOrDefault(tempDir, 10_000, 8_000);

            Assert.Equal(CursorVisibilityDocument.CurrentSchemaVersion, document.SchemaVersion);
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
            var document = new CursorVisibilityDocument
            {
                SourceDurationMs = 12_000,
                EditedDurationMs = 9_000,
                Ranges =
                [
                    new CursorVisibilityRange { Id = " later ", EditedStartMs = 4_000, EditedEndMs = 6_000, Enabled = true },
                    new CursorVisibilityRange { Id = "", EditedStartMs = 1_000, EditedEndMs = 3_000, Enabled = false },
                ],
            };

            document.Save(tempDir);
            var reloaded = CursorVisibilityDocument.Load(CursorVisibilityDocument.GetPath(tempDir));

            Assert.Equal(2, reloaded.Ranges.Count);
            Assert.Equal(1_000, reloaded.Ranges[0].EditedStartMs);
            Assert.Equal(3_000, reloaded.Ranges[0].EditedEndMs);
            Assert.False(reloaded.Ranges[0].Enabled);
            Assert.False(string.IsNullOrWhiteSpace(reloaded.Ranges[0].Id));
            Assert.Equal("later", reloaded.Ranges[1].Id);
            Assert.Equal(4_000, reloaded.Ranges[1].EditedStartMs);
            Assert.Equal(6_000, reloaded.Ranges[1].EditedEndMs);
            Assert.True(reloaded.Ranges[1].Enabled);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Normalize_UsesSourceDurationWhenEditedDurationIsZero()
    {
        var document = new CursorVisibilityDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 0,
        };

        var normalized = CursorVisibilityValidator.Normalize(document);

        Assert.Equal(10_000, normalized.EditedDurationMs, 3);
    }

    [Fact]
    public void Normalize_RejectsOverlappingEnabledRanges()
    {
        var document = new CursorVisibilityDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 5_000,
            Ranges =
            [
                new CursorVisibilityRange { Id = "a", EditedStartMs = 1_000, EditedEndMs = 3_000, Enabled = true },
                new CursorVisibilityRange { Id = "b", EditedStartMs = 2_000, EditedEndMs = 4_000, Enabled = true },
            ],
        };

        Assert.Throws<InvalidDataException>(() => CursorVisibilityValidator.Normalize(document));
    }
}
