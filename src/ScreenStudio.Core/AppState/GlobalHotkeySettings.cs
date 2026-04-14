namespace ScreenStudio.Core.AppState;

public sealed class GlobalHotkeySettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public bool EnableRecordingHotkeys { get; init; } = true;

    public bool EnableShowWindowHotkey { get; init; } = true;

    public static GlobalHotkeySettings CreateDefault() => new();

    public static GlobalHotkeySettings Validate(GlobalHotkeySettings? settings)
    {
        if (settings is null)
            return CreateDefault();

        if (settings.SchemaVersion != CurrentSchemaVersion)
            throw new InvalidDataException(
                $"Unsupported global hotkey settings schema version '{settings.SchemaVersion}'.");

        return new GlobalHotkeySettings
        {
            SchemaVersion = CurrentSchemaVersion,
            EnableRecordingHotkeys = settings.EnableRecordingHotkeys,
            EnableShowWindowHotkey = settings.EnableShowWindowHotkey,
        };
    }
}
