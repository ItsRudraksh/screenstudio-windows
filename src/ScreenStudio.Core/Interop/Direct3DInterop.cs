using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace ScreenStudio.Core.Interop;

/// <summary>
/// Bridges Vortice's ID3D11Device to WinRT's IDirect3DDevice.
/// Required to hand a D3D11 device to Windows.Graphics.Capture APIs.
/// </summary>
internal static class Direct3DInterop
{
    [DllImport("d3d11.dll", EntryPoint = "CreateDirect3D11DeviceFromDXGIDevice",
        SetLastError = false, PreserveSig = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(
        IntPtr dxgiDevice, out IntPtr graphicsDevice);

    /// <summary>
    /// Creates a WinRT IDirect3DDevice wrapping the supplied Vortice D3D11 device.
    /// </summary>
    public static IDirect3DDevice CreateWinRTDevice(ID3D11Device d3d11Device)
    {
        using var dxgiDevice = d3d11Device.QueryInterface<IDXGIDevice>();
        int hr = CreateDirect3D11DeviceFromDXGIDevice(
            dxgiDevice.NativePointer, out IntPtr pUnknown);
        Marshal.ThrowExceptionForHR(hr);
        try
        {
            return MarshalInterface<IDirect3DDevice>.FromAbi(pUnknown);
        }
        finally
        {
            Marshal.Release(pUnknown);
        }
    }
}
