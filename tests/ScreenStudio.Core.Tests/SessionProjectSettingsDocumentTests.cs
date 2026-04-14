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
