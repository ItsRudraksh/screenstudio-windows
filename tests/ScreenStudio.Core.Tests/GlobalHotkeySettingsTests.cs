using ScreenStudio.Core.AppState;

namespace ScreenStudio.Core.Tests;

public sealed class GlobalHotkeySettingsTests
{
    [Fact]
    public void CreateDefault_ReturnsSupportedEnabledDefaults()
    {
        GlobalHotkeySettings settings = GlobalHotkeySettings.CreateDefault();
        GlobalHotkeySettings validated = GlobalHotkeySettings.Validate(settings);

        Assert.Equal(GlobalHotkeySettings.CurrentSchemaVersion, validated.SchemaVersion);
        Assert.True(validated.EnableRecordingHotkeys);
        Assert.True(validated.EnableShowWindowHotkey);
    }

    [Fact]
    public void Validate_RejectsUnsupportedSchemaVersion()
    {
        var settings = new GlobalHotkeySettings
        {
            SchemaVersion = GlobalHotkeySettings.CurrentSchemaVersion + 1,
        };

        Assert.Throws<InvalidDataException>(() => GlobalHotkeySettings.Validate(settings));
    }

    [Fact]
    public void Validate_RoundTripsDisabledFlags()
    {
        var settings = new GlobalHotkeySettings
        {
            SchemaVersion = GlobalHotkeySettings.CurrentSchemaVersion,
            EnableRecordingHotkeys = false,
            EnableShowWindowHotkey = false,
        };

        GlobalHotkeySettings validated = GlobalHotkeySettings.Validate(settings);

        Assert.False(validated.EnableRecordingHotkeys);
        Assert.False(validated.EnableShowWindowHotkey);
        Assert.Equal(GlobalHotkeySettings.CurrentSchemaVersion, validated.SchemaVersion);
    }
}
