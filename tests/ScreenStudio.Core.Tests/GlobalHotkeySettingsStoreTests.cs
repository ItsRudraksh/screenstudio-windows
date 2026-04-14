using System.Text.Json;
using ScreenStudio.Core.AppState;

namespace ScreenStudio.Core.Tests;

public sealed class GlobalHotkeySettingsStoreTests
{
    [Fact]
    public void LoadOrDefault_ReturnsDefaults_WhenFileIsMissing()
    {
        using var temp = new TemporaryDirectory();
        var store = new GlobalHotkeySettingsStore(Path.Combine(temp.Path, "missing.json"));

        GlobalHotkeySettings loaded = store.LoadOrDefault();

        Assert.True(loaded.EnableRecordingHotkeys);
        Assert.True(loaded.EnableShowWindowHotkey);
        Assert.Equal(GlobalHotkeySettings.CurrentSchemaVersion, loaded.SchemaVersion);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsDisabledFlags()
    {
        using var temp = new TemporaryDirectory();
        string settingsPath = Path.Combine(temp.Path, "global_hotkey_settings.json");
        var store = new GlobalHotkeySettingsStore(settingsPath);
        var settings = new GlobalHotkeySettings
        {
            EnableRecordingHotkeys = false,
            EnableShowWindowHotkey = true,
        };

        store.Save(settings);
        GlobalHotkeySettings loaded = store.Load();

        Assert.False(loaded.EnableRecordingHotkeys);
        Assert.True(loaded.EnableShowWindowHotkey);
        Assert.Equal(GlobalHotkeySettings.CurrentSchemaVersion, loaded.SchemaVersion);
    }

    [Fact]
    public void LoadOrDefault_ReturnsDefaults_WhenJsonIsInvalid()
    {
        using var temp = new TemporaryDirectory();
        string settingsPath = Path.Combine(temp.Path, "global_hotkey_settings.json");
        File.WriteAllText(settingsPath, "{ invalid json");

        var store = new GlobalHotkeySettingsStore(settingsPath);
        GlobalHotkeySettings loaded = store.LoadOrDefault();

        Assert.True(loaded.EnableRecordingHotkeys);
        Assert.True(loaded.EnableShowWindowHotkey);
        Assert.Equal(GlobalHotkeySettings.CurrentSchemaVersion, loaded.SchemaVersion);
    }

    [Fact]
    public void Save_OverwritesAtomically_WithoutLeavingCorruptJson()
    {
        using var temp = new TemporaryDirectory();
        string settingsPath = Path.Combine(temp.Path, "global_hotkey_settings.json");
        var store = new GlobalHotkeySettingsStore(settingsPath);

        store.Save(new GlobalHotkeySettings
        {
            EnableRecordingHotkeys = true,
            EnableShowWindowHotkey = false,
        });

        store.Save(new GlobalHotkeySettings
        {
            EnableRecordingHotkeys = false,
            EnableShowWindowHotkey = true,
        });

        string json = File.ReadAllText(settingsPath);
        using JsonDocument document = JsonDocument.Parse(json);

        Assert.False(document.RootElement.GetProperty("enableRecordingHotkeys").GetBoolean());
        Assert.True(document.RootElement.GetProperty("enableShowWindowHotkey").GetBoolean());
        Assert.False(File.Exists($"{settingsPath}.tmp"));
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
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
