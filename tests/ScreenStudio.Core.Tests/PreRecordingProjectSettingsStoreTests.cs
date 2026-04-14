using ScreenStudio.Core.Models;
using ScreenStudio.Core.Presets;

namespace ScreenStudio.Core.Tests;

public sealed class PreRecordingProjectSettingsStoreTests
{
    [Fact]
    public void SaveAndLoad_RoundTripsExportSettingsSnapshot()
    {
        using var temp = new TemporarySettingsDirectory();
        var store = new PreRecordingProjectSettingsStore(Path.Combine(temp.Path, "pre_record_project_settings.json"));
        var settings = CreateSettings();

        store.Save(settings);
        var loaded = store.Load();

        Assert.Equal(settings.PlatformExportPreset, loaded.PlatformExportPreset);
        Assert.Equal(settings.OutputLayoutPreset, loaded.OutputLayoutPreset);
        Assert.Equal(settings.OutputWidth, loaded.OutputWidth);
        Assert.Equal(settings.OutputHeight, loaded.OutputHeight);
        Assert.Equal(settings.OutputFps, loaded.OutputFps);
        Assert.Equal(settings.OutputBitrateMbps, loaded.OutputBitrateMbps);
        Assert.Equal(settings.OutputFormat, loaded.OutputFormat);
    }

    [Fact]
    public void LoadOrDefault_ReturnsFreshDefaults_WhenFileIsMissing()
    {
        using var temp = new TemporarySettingsDirectory();
        var store = new PreRecordingProjectSettingsStore(Path.Combine(temp.Path, "missing.json"));

        var loaded = store.LoadOrDefault();

        Assert.Equal(PlatformExportPreset.Custom, loaded.PlatformExportPreset);
        Assert.Equal(OutputLayoutPreset.SourceDefault, loaded.OutputLayoutPreset);
        Assert.Equal(20, loaded.OutputBitrateMbps);
    }

    [Fact]
    public void LoadOrDefault_ReturnsFreshDefaults_WhenFileIsCorrupt()
    {
        using var temp = new TemporarySettingsDirectory();
        string path = Path.Combine(temp.Path, "pre_record_project_settings.json");
        File.WriteAllText(path, "{ not valid json");

        var store = new PreRecordingProjectSettingsStore(path);
        var loaded = store.LoadOrDefault();

        Assert.Equal(PlatformExportPreset.Custom, loaded.PlatformExportPreset);
        Assert.Equal(OutputLayoutPreset.SourceDefault, loaded.OutputLayoutPreset);
        Assert.Equal(20, loaded.OutputBitrateMbps);
    }

    private static ExportSettings CreateSettings() => new()
    {
        PlatformExportPreset = PlatformExportPreset.YouTube,
        OutputLayoutPreset = OutputLayoutPreset.SourceDefault,
        OutputWidth = 1920,
        OutputHeight = 1080,
        OutputFps = 60,
        OutputBitrateMbps = 20,
        OutputFormat = ExportFormat.Mp4,
    };

    private sealed class TemporarySettingsDirectory : IDisposable
    {
        public TemporarySettingsDirectory()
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
