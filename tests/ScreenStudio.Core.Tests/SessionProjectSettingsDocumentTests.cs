using ScreenStudio.Core.Models;
using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Tests;

public sealed class SessionProjectSettingsDocumentTests
{
    [Fact]
    public void SaveAndLoad_RoundTripsInitialExportSettings()
    {
        using var temp = new TemporarySessionDirectory();
        var document = new SessionProjectSettingsDocument
        {
            InitialExportSettings = CreateSettings(),
        };

        document.Save(temp.Path);

        string path = SessionProjectSettingsDocument.GetPath(temp.Path);
        var loaded = SessionProjectSettingsDocument.Load(path);

        Assert.True(File.Exists(path));
        Assert.Equal(OutputLayoutPreset.Vertical9x16, loaded.InitialExportSettings.OutputLayoutPreset);
        Assert.Equal(PlatformExportPreset.Shorts, loaded.InitialExportSettings.PlatformExportPreset);
        Assert.Equal(1080, loaded.InitialExportSettings.OutputWidth);
        Assert.Equal(1920, loaded.InitialExportSettings.OutputHeight);
        Assert.Equal(30, loaded.InitialExportSettings.OutputFps);
        Assert.Equal(14, loaded.InitialExportSettings.OutputBitrateMbps);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsRecordingRegion()
    {
        using var temp = new TemporarySessionDirectory();
        var document = new SessionProjectSettingsDocument
        {
            InitialExportSettings = CreateSettings(),
            RecordingRegion = new RecordingRegionContract
            {
                SourceDisplayName = "Display 1",
                SourceWidth = 2560,
                SourceHeight = 1440,
                Left = 320,
                Top = 180,
                Width = 1280,
                Height = 720,
            },
        };

        document.Save(temp.Path);

        var loaded = SessionProjectSettingsDocument.Load(SessionProjectSettingsDocument.GetPath(temp.Path));

        Assert.NotNull(loaded.RecordingRegion);
        Assert.Equal("Display 1", loaded.RecordingRegion!.SourceDisplayName);
        Assert.Equal(2560, loaded.RecordingRegion.SourceWidth);
        Assert.Equal(1440, loaded.RecordingRegion.SourceHeight);
        Assert.Equal(320, loaded.RecordingRegion.Left);
        Assert.Equal(180, loaded.RecordingRegion.Top);
        Assert.Equal(1280, loaded.RecordingRegion.Width);
        Assert.Equal(720, loaded.RecordingRegion.Height);
    }

    [Fact]
    public void Load_AllowsSchemaVersionOneWithoutRecordingRegion()
    {
        using var temp = new TemporarySessionDirectory();
        string path = SessionProjectSettingsDocument.GetPath(temp.Path);
        File.WriteAllText(path, """
        {
          "schemaVersion": 1,
          "initialExportSettings": {
            "outputWidth": 1280,
            "outputHeight": 720,
            "outputBitrateMbps": 16
          }
        }
        """);

        var loaded = SessionProjectSettingsDocument.Load(path);

        Assert.Null(loaded.RecordingRegion);
        Assert.Equal(1280, loaded.InitialExportSettings.OutputWidth);
        Assert.Equal(720, loaded.InitialExportSettings.OutputHeight);
        Assert.Equal(16, loaded.InitialExportSettings.OutputBitrateMbps);
    }

    [Fact]
    public void Load_RejectsUnsupportedSchemaVersion()
    {
        using var temp = new TemporarySessionDirectory();
        string path = SessionProjectSettingsDocument.GetPath(temp.Path);
        File.WriteAllText(path, """
        {
          "schemaVersion": 99,
          "initialExportSettings": {
            "outputBitrateMbps": 20
          }
        }
        """);

        var ex = Assert.Throws<InvalidDataException>(() => SessionProjectSettingsDocument.Load(path));
        Assert.Contains("Unsupported", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static ExportSettings CreateSettings() => new()
    {
        PlatformExportPreset = PlatformExportPreset.Shorts,
        OutputLayoutPreset = OutputLayoutPreset.Vertical9x16,
        OutputWidth = 1080,
        OutputHeight = 1920,
        OutputFps = 30,
        OutputBitrateMbps = 14,
        OutputFormat = ExportFormat.Mp4,
    };

    private sealed class TemporarySessionDirectory : IDisposable
    {
        public TemporarySessionDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "ScreenStudio.Core.Tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
    }
}
