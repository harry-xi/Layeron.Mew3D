using System.Diagnostics;

using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Direct2D;
using Aprillz.MewUI.Resources;

namespace Layeron.Mew3D.Windows;

/// <summary>
/// Direct2D GPU host. A hidden WGL context renders into a D3D11 texture registered with
/// <c>WGL_NV_DX_interop</c>; Direct2D then samples that texture through a DXGI surface. No
/// per-frame CPU copy and no Skia dependency.
/// </summary>
internal sealed class Direct2D3DHost : Wgl3DHostBase
{
    private readonly Direct2DGraphicsFactory _factory;

    private nint _interopDevice;
    private nint _wglObject;
    private nint _d3d11Texture;

    public Direct2D3DHost(Direct2DGraphicsFactory factory)
        : base("GPU zero-copy (Mew3D GL -> WGL_NV_DX_interop -> D3D11 -> Direct2D)")
    {
        _factory = factory;
    }

    protected override void OnContextCreated(WglContext context)
    {
        if (!WglDxInterop.LoadInterop())
        {
            throw new PlatformNotSupportedException(
                "WGL_NV_DX_interop is not exposed by this OpenGL driver; Direct2D zero-copy is unavailable.");
        }

        nint device = _factory.NativeD3D11Device;
        if (device == 0)
        {
            throw new InvalidOperationException("Direct2D did not initialize a D3D11 device.");
        }

        _interopDevice = WglDxInterop.DXOpenDevice(device);
        if (_interopDevice == 0)
        {
            throw new InvalidOperationException("wglDXOpenDeviceNV failed on Direct2D's D3D11 device.");
        }
    }

    protected override void AllocateSurface(int pixelWidth, int pixelHeight)
    {
        AllocateSharedTexture(pixelWidth, pixelHeight);

        using var source = new D3D11TextureRasterSource(_d3d11Texture, pixelWidth, pixelHeight);
        Image = _factory.CreateImageView(source);
        if (Image is null)
        {
            throw new InvalidOperationException("Direct2D could not create an image over the shared D3D11 texture.");
        }
    }

    public override IImage? Paint(Scene scene, int pixelWidth, int pixelHeight)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        WglContext? context = Context;
        Gl3DRenderer? renderer = Renderer;
        IImage? image = Image;
        if (context is null || renderer is null || image is null || _wglObject == 0)
        {
            return null;
        }

        try
        {
            context.MakeCurrent();
            if (!WglDxInterop.DXLockObject(_interopDevice, _wglObject))
            {
                throw new InvalidOperationException("wglDXLockObjectsNV failed.");
            }

            try
            {
                Gl.BindFramebuffer(Gl.GL_FRAMEBUFFER, GlFramebuffer);
                Gl.Viewport(0, 0, pixelWidth, pixelHeight);
                // D3D11/D2D interpret texture row 0 as the top of the image.
                renderer.Render(scene, pixelWidth, pixelHeight, flipY: true);
                Gl.Flush();
                if (Gl.CheckError("Direct2D3DHost.Paint") is { } glError)
                {
                    throw new InvalidOperationException(glError);
                }
            }
            finally
            {
                WglDxInterop.DXUnlockObject(_interopDevice, _wglObject);
            }

            LastError = null;
            return image;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return null;
        }
    }

    private void AllocateSharedTexture(int width, int height)
    {
        var descriptor = new WglDxInterop.D3D11_TEXTURE2D_DESC
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = WglDxInterop.DXGI_FORMAT_B8G8R8A8_UNORM,
            SampleDesc = new WglDxInterop.DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            Usage = WglDxInterop.D3D11_USAGE_DEFAULT,
            BindFlags = WglDxInterop.D3D11_BIND_RENDER_TARGET | WglDxInterop.D3D11_BIND_SHADER_RESOURCE,
            CPUAccessFlags = 0,
            MiscFlags = WglDxInterop.D3D11_RESOURCE_MISC_SHARED,
        };

        int hr = WglDxInterop.CreateTexture2D(_factory.NativeD3D11Device, descriptor, out _d3d11Texture);
        if (hr < 0 || _d3d11Texture == 0)
        {
            throw new InvalidOperationException($"ID3D11Device::CreateTexture2D failed with 0x{hr:X8}.");
        }

        Gl.GenTexture(out uint glTexture);
        GlTexture = glTexture;
        if (glTexture == 0)
        {
            throw new InvalidOperationException("glGenTextures returned 0.");
        }

        _wglObject = WglDxInterop.DXRegisterObject(
            _interopDevice, _d3d11Texture, glTexture,
            WglDxInterop.GL_TEXTURE_2D, WglDxInterop.WGL_ACCESS_WRITE_DISCARD_NV);
        if (_wglObject == 0)
        {
            throw new InvalidOperationException("wglDXRegisterObjectNV failed.");
        }

        if (!WglDxInterop.DXLockObject(_interopDevice, _wglObject))
        {
            throw new InvalidOperationException("wglDXLockObjectsNV failed during FBO setup.");
        }

        try
        {
            CreateFramebufferWithDepth(
                width, height, "The WGL_NV_DX_interop framebuffer is incomplete after attaching depth.");
        }
        finally
        {
            WglDxInterop.DXUnlockObject(_interopDevice, _wglObject);
            Gl.BindFramebuffer(Gl.GL_FRAMEBUFFER, 0);
        }

        if (Gl.CheckError("Direct2D3DHost.AllocateSurface") is { } surfaceError)
        {
            throw new InvalidOperationException(surfaceError);
        }
    }

    protected override void OnReleaseGlResources(bool contextCurrent)
    {
        if (_wglObject == 0)
        {
            return;
        }

        if (contextCurrent)
        {
            WglDxInterop.DXUnregisterObject(_interopDevice, _wglObject);
        }
        else
        {
            Debug.WriteLine(
                "[Mew3D] Could not unregister the WGL_NV_DX_interop object without a current context; it is reclaimed with the context.");
        }

        _wglObject = 0;
    }

    protected override void OnReleasePlatformResources()
    {
        if (_d3d11Texture != 0)
        {
            WglDxInterop.Release(_d3d11Texture);
            _d3d11Texture = 0;
        }
    }

    protected override void OnBeforeContextDisposed()
    {
        if (_interopDevice != 0)
        {
            WglDxInterop.DXCloseDevice(_interopDevice);
            _interopDevice = 0;
        }
    }

    private sealed class D3D11TextureRasterSource : IExternalRasterSource
    {
        private readonly nint _texture2D;

        public D3D11TextureRasterSource(nint texture2D, int pixelWidth, int pixelHeight)
        {
            _texture2D = texture2D;
            PixelWidth = pixelWidth;
            PixelHeight = pixelHeight;
        }

        public int PixelWidth { get; }
        public int PixelHeight { get; }
        public int Version => 0;
        public RenderPixelFormat Format => RenderPixelFormat.Bgra8888Premultiplied;
        public BitmapAlphaMode AlphaMode => BitmapAlphaMode.Premultiplied;
        public bool YFlipped => false;
        public SurfaceCapabilities Capabilities =>
            SurfaceCapabilities.ExternalHandle |
            SurfaceCapabilities.ExternallySynchronized |
            SurfaceCapabilities.GpuSampleable |
            SurfaceCapabilities.Alpha |
            SurfaceCapabilities.Premultiplied;

        public IReadOnlyList<ExternalRasterPlane> Planes =>
        [
            new ExternalRasterPlane(0, _texture2D, PixelWidth, PixelHeight, 0, Format)
        ];

        public IExternalRasterLease Acquire()
        {
            if (_texture2D == 0)
            {
                throw new ObjectDisposedException(nameof(D3D11TextureRasterSource));
            }

            return new Lease(this);
        }

        public void Dispose()
        {
        }

        private sealed class Lease : IExternalRasterLease
        {
            private readonly D3D11TextureRasterSource _source;

            public Lease(D3D11TextureRasterSource source) => _source = source;

            public int PixelWidth => _source.PixelWidth;
            public int PixelHeight => _source.PixelHeight;
            public bool YFlipped => false;
            public nint NativeHandle => _source._texture2D;
            public nint NativeAlternateHandle => 0;

            public void Dispose()
            {
            }
        }
    }
}
