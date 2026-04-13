using ScreenStudio.Core.Editing;

namespace ScreenStudio.Core.Tests;

public sealed class WebcamLayoutDocumentTests
{
    [Fact]
    public void LoadOrDefault_MissingFile_ReturnsImplicitPipDocument()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var document = WebcamLayoutDocument.LoadOrDefault(tempDir, 10_000, 8_000);

            Assert.Equal(WebcamLayoutDocument.CurrentSchemaVersion, document.SchemaVersion);
            Assert.Equal(10_000, document.SourceDurationMs);
            Assert.Equal(8_000, document.EditedDurationMs);
            Assert.Empty(document.Events);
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
            var document = new WebcamLayoutDocument
            {
                SourceDurationMs = 12_000,
                EditedDurationMs = 9_000,
                Events =
                [
                    new WebcamLayoutEvent { Id = " later ", EditedStartMs = 4_000, EditedEndMs = 6_000, Mode = WebcamLayoutMode.FullScreen, Enabled = true },
                    new WebcamLayoutEvent { Id = "", EditedStartMs = 1_000, EditedEndMs = 3_000, Mode = WebcamLayoutMode.Hidden, Enabled = false },
                ],
            };

            document.Save(tempDir);
            var reloaded = WebcamLayoutDocument.Load(WebcamLayoutDocument.GetPath(tempDir));

            Assert.Equal(2, reloaded.Events.Count);
            Assert.Equal(1_000, reloaded.Events[0].EditedStartMs);
            Assert.Equal(3_000, reloaded.Events[0].EditedEndMs);
            Assert.False(reloaded.Events[0].Enabled);
            Assert.False(string.IsNullOrWhiteSpace(reloaded.Events[0].Id));
            Assert.Equal("later", reloaded.Events[1].Id);
            Assert.Equal(4_000, reloaded.Events[1].EditedStartMs);
            Assert.Equal(6_000, reloaded.Events[1].EditedEndMs);
            Assert.Equal(WebcamLayoutMode.FullScreen, reloaded.Events[1].Mode);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SaveAndLoad_RoundTripsEditOperationOutput()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            WebcamLayoutDocument document = WebcamLayoutDocument.CreateDefault(10_000, 8_000);
            document = WebcamLayoutEditOperations.AddEvent(
                document,
                new WebcamLayoutEvent
                {
                    Id = "intro",
                    EditedStartMs = 1_500,
                    EditedEndMs = 3_500,
                    Mode = WebcamLayoutMode.FullScreen,
                });
            document = WebcamLayoutEditOperations.AddEvent(
                document,
                new WebcamLayoutEvent
                {
                    Id = "hidden",
                    EditedStartMs = 5_500,
                    EditedEndMs = 6_500,
                    Mode = WebcamLayoutMode.Hidden,
                });

            document.Save(tempDir);
            var reloaded = WebcamLayoutDocument.Load(WebcamLayoutDocument.GetPath(tempDir));

            Assert.Equal(2, reloaded.Events.Count);
            Assert.Equal("intro", reloaded.Events[0].Id);
            Assert.Equal(1_500, reloaded.Events[0].EditedStartMs, 3);
            Assert.Equal(3_500, reloaded.Events[0].EditedEndMs, 3);
            Assert.Equal(WebcamLayoutMode.FullScreen, reloaded.Events[0].Mode);
            Assert.Equal("hidden", reloaded.Events[1].Id);
            Assert.Equal(5_500, reloaded.Events[1].EditedStartMs, 3);
            Assert.Equal(6_500, reloaded.Events[1].EditedEndMs, 3);
            Assert.Equal(WebcamLayoutMode.Hidden, reloaded.Events[1].Mode);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Normalize_LegacySchema_MigratesPointEventsToRanges()
    {
        var document = new WebcamLayoutDocument
        {
            SchemaVersion = 1,
            SourceDurationMs = 10_000,
            EditedDurationMs = 8_000,
            Events =
            [
                new WebcamLayoutEvent { Id = "first", EditedTimestampMs = 1_000, Mode = WebcamLayoutMode.FullScreen },
                new WebcamLayoutEvent { Id = "second", EditedTimestampMs = 4_000, Mode = WebcamLayoutMode.Hidden },
            ],
        };

        var normalized = WebcamLayoutValidator.Normalize(document);

        Assert.Equal(WebcamLayoutDocument.CurrentSchemaVersion, normalized.SchemaVersion);
        Assert.Collection(
            normalized.Events,
            webcamEvent =>
            {
                Assert.Equal("first", webcamEvent.Id);
                Assert.Equal(1_000, webcamEvent.EditedStartMs, 3);
                Assert.Equal(4_000, webcamEvent.EditedEndMs, 3);
            },
            webcamEvent =>
            {
                Assert.Equal("second", webcamEvent.Id);
                Assert.Equal(4_000, webcamEvent.EditedStartMs, 3);
                Assert.Equal(8_000, webcamEvent.EditedEndMs, 3);
            });
    }

    [Fact]
    public void Normalize_RejectsUnsupportedSchemaVersion()
    {
        var document = new WebcamLayoutDocument
        {
            SchemaVersion = 99,
            SourceDurationMs = 10_000,
            EditedDurationMs = 10_000,
        };

        Assert.Throws<InvalidDataException>(() => WebcamLayoutValidator.Normalize(document));
    }

    [Fact]
    public void Normalize_RejectsRangeOutsideEditedDuration()
    {
        var document = new WebcamLayoutDocument
        {
            SchemaVersion = WebcamLayoutDocument.CurrentSchemaVersion,
            SourceDurationMs = 10_000,
            EditedDurationMs = 5_000,
            Events =
            [
                new WebcamLayoutEvent { EditedStartMs = 4_000, EditedEndMs = 6_000, Mode = WebcamLayoutMode.Hidden },
            ],
        };

        Assert.Throws<InvalidDataException>(() => WebcamLayoutValidator.Normalize(document));
    }

    [Fact]
    public void Normalize_RejectsOverlappingEnabledRanges()
    {
        var document = new WebcamLayoutDocument
        {
            SourceDurationMs = 10_000,
            EditedDurationMs = 5_000,
            Events =
            [
                new WebcamLayoutEvent { Id = "a", EditedStartMs = 1_000, EditedEndMs = 3_000, Mode = WebcamLayoutMode.Hidden, Enabled = true },
                new WebcamLayoutEvent { Id = "b", EditedStartMs = 2_000, EditedEndMs = 4_000, Mode = WebcamLayoutMode.FullScreen, Enabled = true },
            ],
        };

        Assert.Throws<InvalidDataException>(() => WebcamLayoutValidator.Normalize(document));
    }
}
