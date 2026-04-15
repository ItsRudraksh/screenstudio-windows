using ScreenStudio.Core.AppState;

namespace ScreenStudio.Core.Tests.Hotkeys;

public sealed class GlobalHotkeyAdvertisementPolicyTests
{
    [Fact]
    public void CanAdvertise_ReturnsFalse_WhenHotkeyIsDisabledBySetting()
    {
        bool canAdvertise = GlobalHotkeyAdvertisementPolicy.CanAdvertise(
            isEnabledBySetting: false,
            isRegisteredActive: true);

        Assert.False(canAdvertise);
    }

    [Fact]
    public void CanAdvertise_ReturnsFalse_WhenHotkeyIsNotRegisteredActive()
    {
        bool canAdvertise = GlobalHotkeyAdvertisementPolicy.CanAdvertise(
            isEnabledBySetting: true,
            isRegisteredActive: false);

        Assert.False(canAdvertise);
    }

    [Fact]
    public void CanAdvertise_ReturnsTrue_WhenHotkeyIsEnabledAndRegisteredActive()
    {
        bool canAdvertise = GlobalHotkeyAdvertisementPolicy.CanAdvertise(
            isEnabledBySetting: true,
            isRegisteredActive: true);

        Assert.True(canAdvertise);
    }
}
