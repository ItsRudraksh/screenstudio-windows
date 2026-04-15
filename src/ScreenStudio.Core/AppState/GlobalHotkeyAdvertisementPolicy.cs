namespace ScreenStudio.Core.AppState;

public static class GlobalHotkeyAdvertisementPolicy
{
    public static bool CanAdvertise(bool isEnabledBySetting, bool isRegisteredActive) =>
        isEnabledBySetting && isRegisteredActive;
}
