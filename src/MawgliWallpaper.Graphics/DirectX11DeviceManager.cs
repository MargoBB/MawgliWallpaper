using Vortice.Direct3D;
using Vortice.Direct3D11;
using static Vortice.Direct3D11.D3D11;

namespace MawgliWallpaper.Graphics;

internal static class DirectX11DeviceManager
{
    private static readonly object Sync = new();
    private static ID3D11Device? _device;
    private static int _leases;
    public static ID3D11Device Acquire()
    {
        lock (Sync)
        {
            if (_device is null)
                D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
                    [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0], out _device).CheckError();
            _leases++;
            return _device!;
        }
    }
    public static void Release()
    {
        lock (Sync)
        {
            if (_leases > 0) _leases--;
            if (_leases != 0) return;
            _device?.Dispose(); _device = null;
        }
    }
}
