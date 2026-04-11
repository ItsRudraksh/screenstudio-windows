using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Windows.Graphics.DirectX.Direct3D11;

namespace ScreenStudio.Core.Interop;

/// <summary>
/// Extracts an ID3D11Texture2D from a WinRT IDirect3DSurface delivered by WGC.
///
/// The correct CsWinRT pattern is to use the WinRT.IUnknownExtensions.As&lt;T&gt;()
/// extension (via WinRT.MarshalInterface or the generated interop projection).
/// Direct C# casting and Marshal.GetIUnknownForObject both fail because CsWinRT
/// wraps WinRT objects as IInspectable RCWs and doesn't route QueryInterface
/// through the managed cast operator for [ComImport] interfaces.
///
/// Using WinRT.CastExtensions.As&lt;T&gt;() is the documented approach for interop
/// between CsWinRT projections and raw COM interfaces.
/// </summary>
internal static class SurfaceInterop
{
    // IID of ID3D11Texture2D
    private static readonly Guid IID_ID3D11Texture2D =
        new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    [ComImport]
    [Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess
    {
        IntPtr GetInterface([In] ref Guid iid);
    }

    /// <summary>
    /// Gets the underlying ID3D11Texture2D from a WinRT IDirect3DSurface.
    /// Uses WinRT.CastExtensions.As to cross the CsWinRT RCW boundary.
    /// </summary>
    public static ID3D11Texture2D GetTextureFromSurface(IDirect3DSurface surface)
    {
        // WinRT.CastExtensions.As<T>() performs QueryInterface through the 
        // CsWinRT projection correctly — unlike a C# cast or GetIUnknownForObject.
        var access = WinRT.CastExtensions.As<IDirect3DDxgiInterfaceAccess>(surface);
        var iid = IID_ID3D11Texture2D;
        IntPtr texPtr = access.GetInterface(ref iid);
        return new ID3D11Texture2D(texPtr);
    }
}
