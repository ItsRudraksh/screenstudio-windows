using Vortice.DXGI;

namespace ScreenStudio.Core.Export;

public static class GraphicsAdapterInventory
{
    public static IReadOnlyList<GraphicsAdapterInfo> GetAvailableAdapters()
    {
        var adapters = new List<GraphicsAdapterInfo>();

        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();

        for (uint index = 0; ; index++)
        {
            var result = factory.EnumAdapters1(index, out IDXGIAdapter1? adapter);
            if (result.Failure || adapter is null)
                break;

            using (adapter)
            {
                var description = adapter.Description1;
                var info = CreateInfo(
                    description.Description,
                    unchecked((int)description.VendorId),
                    description.Flags);

                if (!info.IsSoftware)
                    adapters.Add(info);
            }
        }

        return adapters;
    }

    internal static GraphicsAdapterInfo CreateInfo(
        string description,
        int vendorId,
        AdapterFlags flags)
    {
        var normalizedDescription = string.IsNullOrWhiteSpace(description)
            ? "Unknown Adapter"
            : description.Trim();

        bool isSoftware = (flags & AdapterFlags.Software) != 0
            || IsSoftwareAdapterDescription(normalizedDescription);

        return new GraphicsAdapterInfo(
            normalizedDescription,
            vendorId,
            isSoftware,
            ClassifyVendor(vendorId));
    }

    internal static GraphicsAdapterVendor ClassifyVendor(int vendorId) => vendorId switch
    {
        0x10DE => GraphicsAdapterVendor.Nvidia,
        0x1002 => GraphicsAdapterVendor.Amd,
        0x8086 => GraphicsAdapterVendor.Intel,
        _ => GraphicsAdapterVendor.Unknown,
    };

    internal static bool IsSoftwareAdapterDescription(string description) =>
        description.Contains("Microsoft Basic Render Driver", StringComparison.OrdinalIgnoreCase)
        || description.Contains("Basic Render Driver", StringComparison.OrdinalIgnoreCase);
}
