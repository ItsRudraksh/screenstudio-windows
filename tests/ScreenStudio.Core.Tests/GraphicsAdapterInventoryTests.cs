using ScreenStudio.Core.Export;
using Vortice.DXGI;

namespace ScreenStudio.Core.Tests;

public class GraphicsAdapterInventoryTests
{
    [Theory]
    [InlineData(0x10DE, GraphicsAdapterVendor.Nvidia)]
    [InlineData(0x1002, GraphicsAdapterVendor.Amd)]
    [InlineData(0x8086, GraphicsAdapterVendor.Intel)]
    [InlineData(0x1234, GraphicsAdapterVendor.Unknown)]
    public void ClassifyVendor_ReturnsExpectedVendor(int vendorId, GraphicsAdapterVendor expected)
    {
        Assert.Equal(expected, GraphicsAdapterInventory.ClassifyVendor(vendorId));
    }

    [Fact]
    public void CreateInfo_FlagsSoftwareAdapterFromDxgiFlag()
    {
        var info = GraphicsAdapterInventory.CreateInfo(
            "Generic Adapter",
            0x10DE,
            AdapterFlags.Software);

        Assert.True(info.IsSoftware);
        Assert.Equal(GraphicsAdapterVendor.Nvidia, info.Vendor);
    }

    [Fact]
    public void CreateInfo_FlagsMicrosoftBasicRenderDriverAsSoftware()
    {
        var info = GraphicsAdapterInventory.CreateInfo(
            "Microsoft Basic Render Driver",
            0,
            AdapterFlags.None);

        Assert.True(info.IsSoftware);
        Assert.Equal(GraphicsAdapterVendor.Unknown, info.Vendor);
    }
}
