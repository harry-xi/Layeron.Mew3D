using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Layeron.Mew3D.Windows;

/// <summary>
/// <c>WGL_NV_DX_interop</c> plus the single D3D11 vtable call needed to allocate the shared
/// texture. The pattern mirrors MewUI.Skia's Direct2D interop host.
/// </summary>
internal static unsafe partial class WglDxInterop
{
    public const uint GL_TEXTURE_2D = 0x0DE1;
    public const uint WGL_ACCESS_READ_ONLY_NV = 0x00000000;
    public const uint WGL_ACCESS_READ_WRITE_NV = 0x00000001;
    public const uint WGL_ACCESS_WRITE_DISCARD_NV = 0x00000002;

    private static delegate* unmanaged<nint, nint> _dxOpenDevice;
    private static delegate* unmanaged<nint, byte> _dxCloseDevice;
    private static delegate* unmanaged<nint, nint, uint, uint, uint, nint> _dxRegisterObject;
    private static delegate* unmanaged<nint, nint, byte> _dxUnregisterObject;
    private static delegate* unmanaged<nint, int, nint*, byte> _dxLockObjects;
    private static delegate* unmanaged<nint, int, nint*, byte> _dxUnlockObjects;
    private static bool _loaded;

    public static bool LoadInterop()
    {
        if (_loaded)
        {
            return true;
        }

        // WGL_NV_DX_interop availability is a property of the installed OpenGL driver. A driver
        // that does not expose these entry points cannot start doing so while this process runs;
        // updating the driver requires restarting the process (no hot-reload path is implemented).

        // wglGetProcAddress resolves extension entry points in the context that is current on this
        // thread, so callers must make their own WGL context current before calling LoadInterop.
        _dxOpenDevice = (delegate* unmanaged<nint, nint>)WglGetProcAddress("wglDXOpenDeviceNV");
        _dxCloseDevice = (delegate* unmanaged<nint, byte>)WglGetProcAddress("wglDXCloseDeviceNV");
        _dxRegisterObject = (delegate* unmanaged<nint, nint, uint, uint, uint, nint>)WglGetProcAddress("wglDXRegisterObjectNV");
        _dxUnregisterObject = (delegate* unmanaged<nint, nint, byte>)WglGetProcAddress("wglDXUnregisterObjectNV");
        _dxLockObjects = (delegate* unmanaged<nint, int, nint*, byte>)WglGetProcAddress("wglDXLockObjectsNV");
        _dxUnlockObjects = (delegate* unmanaged<nint, int, nint*, byte>)WglGetProcAddress("wglDXUnlockObjectsNV");

        _loaded = _dxOpenDevice != null && _dxCloseDevice != null
            && _dxRegisterObject != null && _dxUnregisterObject != null
            && _dxLockObjects != null && _dxUnlockObjects != null;
        return _loaded;
    }

    public static nint DXOpenDevice(nint d3d11Device) => _dxOpenDevice(d3d11Device);
    public static bool DXCloseDevice(nint interopDevice) => _dxCloseDevice(interopDevice) != 0;

    public static nint DXRegisterObject(nint interopDevice, nint dxObject, uint glName, uint type, uint access)
        => _dxRegisterObject(interopDevice, dxObject, glName, type, access);

    public static bool DXUnregisterObject(nint interopDevice, nint obj)
        => _dxUnregisterObject(interopDevice, obj) != 0;

    public static bool DXLockObject(nint interopDevice, nint obj)
        => _dxLockObjects(interopDevice, 1, &obj) != 0;

    public static bool DXUnlockObject(nint interopDevice, nint obj)
        => _dxUnlockObjects(interopDevice, 1, &obj) != 0;

    [StructLayout(LayoutKind.Sequential)]
    public struct DXGI_SAMPLE_DESC
    {
        public uint Count;
        public uint Quality;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D11_TEXTURE2D_DESC
    {
        public uint Width;
        public uint Height;
        public uint MipLevels;
        public uint ArraySize;
        public uint Format;
        public DXGI_SAMPLE_DESC SampleDesc;
        public uint Usage;
        public uint BindFlags;
        public uint CPUAccessFlags;
        public uint MiscFlags;
    }

    public const uint DXGI_FORMAT_B8G8R8A8_UNORM = 87;
    public const uint D3D11_USAGE_DEFAULT = 0;
    public const uint D3D11_BIND_SHADER_RESOURCE = 0x8;
    public const uint D3D11_BIND_RENDER_TARGET = 0x20;
    public const uint D3D11_RESOURCE_MISC_SHARED = 0x2;

    private const int Slot_ID3D11Device_CreateTexture2D = 5;

    public static int CreateTexture2D(nint d3d11Device, in D3D11_TEXTURE2D_DESC desc, out nint texture)
    {
        texture = 0;
        fixed (D3D11_TEXTURE2D_DESC* descPointer = &desc)
        fixed (nint* outPointer = &texture)
        {
            var function = (delegate* unmanaged<nint, D3D11_TEXTURE2D_DESC*, void*, nint*, int>)
                Vtable(d3d11Device, Slot_ID3D11Device_CreateTexture2D);
            return function(d3d11Device, descPointer, null, outPointer);
        }
    }

    public static uint Release(nint obj)
    {
        if (obj == 0)
        {
            return 0;
        }

        var function = (delegate* unmanaged<nint, uint>)Vtable(obj, 2);
        return function(obj);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void* Vtable(nint iface, int slot)
    {
        void** table = *(void***)iface;
        return table[slot];
    }

    [SuppressMessage("Interoperability", "SYSLIB1054", Justification = "Only used on Windows; AOT-safe UTF-8 entry point.")]
    [DllImport("opengl32.dll", EntryPoint = "wglGetProcAddress", CharSet = CharSet.Ansi)]
    private static extern nint WglGetProcAddress(string name);
}
