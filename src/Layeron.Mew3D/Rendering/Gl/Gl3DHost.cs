using Aprillz.MewUI.Rendering;

namespace Layeron.Mew3D;

/// <summary>
/// Zero-copy host for MewUI's OpenGL backends. It follows the same contract as MewUI.Skia's
/// <c>SkiaGLSurfaceHost</c>: ask the backend for an externally writable surface, render into the
/// texture/FBO it exposes, and hand the resulting image back to the UI without a readback.
/// </summary>
internal sealed class Gl3DHost : IMew3DSurfaceHost
{
    private readonly IGraphicsFactory _factory;
    private IExternalWritableGpuSurface? _surface;
    private IImage? _image;
    private Gl3DRenderer? _renderer;
    private uint _depthRenderbuffer;
    private GpuResourceAffinity? _affinity;
    private int _pixelWidth;
    private int _pixelHeight;
    private bool _disposed;

    public Gl3DHost(IGraphicsFactory factory)
    {
        _factory = factory;
    }

    public int PixelWidth => _pixelWidth;
    public int PixelHeight => _pixelHeight;
    public bool SurfaceInvalidated { get; private set; }
    public string? LastError { get; private set; }
    public string Description { get; private set; } = "Pending";

    public static bool IsSupportedBackend(IGraphicsFactory factory)
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
        {
            return false;
        }

        return factory.Backend is "MewVG.Win32" or "MewVG.X11" or "MewVG.Framebuffer";
    }

    public bool EnsureSurface(int pixelWidth, int pixelHeight)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (pixelWidth <= 0 || pixelHeight <= 0)
        {
            return false;
        }

        if (_surface is not null && _image is not null && pixelWidth == _pixelWidth && pixelHeight == _pixelHeight)
        {
            return true;
        }

        ReleaseSurfaceResources();
        SurfaceInvalidated = false;

        if (!GlContext.IsCurrent())
        {
            LastError = "No OpenGL context is current on the render thread.";
            return false;
        }

        IExternalWritableGpuSurface? surface = null;
        try
        {
            IRenderSurface created = _factory.CreateSurface(RenderSurfaceDescriptor.ExternalGpuWritable(
                pixelWidth, pixelHeight, dpiScale: 1.0, hasAlpha: true, debugName: "Mew3D"));

            surface = created as IExternalWritableGpuSurface;
            if (surface is null)
            {
                created.Dispose();
                LastError = $"Backend {_factory.Backend} did not return an externally writable GPU surface.";
                return false;
            }

            _surface = surface;
            using (IExternalGpuWriteScope scope = surface.BeginExternalWrite())
            {
                uint framebuffer = (uint)scope.NativeAlternateHandle;
                if (framebuffer == 0)
                {
                    throw new InvalidOperationException("The backend external-write scope did not expose a framebuffer.");
                }

                _renderer = new Gl3DRenderer();
                _renderer.Initialize();
                _depthRenderbuffer = _renderer.CreateDepthAttachment(framebuffer, pixelWidth, pixelHeight, out bool complete);
                if (!complete)
                {
                    throw new InvalidOperationException("The backend framebuffer is incomplete after attaching a depth buffer.");
                }

                _affinity = (scope as IGpuResourceAffinityProvider)?.Affinity;
            }

            _image = _factory.CreateImageView(surface);
            if (_image is null)
            {
                throw new InvalidOperationException("The backend could not create an image view over the 3D surface.");
            }

            _pixelWidth = pixelWidth;
            _pixelHeight = pixelHeight;
            Description = "GPU zero-copy (Mew3D GL -> backend texture, depth buffer)";
            LastError = null;
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            ReleaseSurfaceResources();
            return false;
        }
    }

    public IImage? Paint(Scene scene, int pixelWidth, int pixelHeight)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_surface is null || _renderer is null || _image is null)
        {
            return null;
        }

        try
        {
            using IExternalGpuWriteScope scope = _surface.BeginExternalWrite();
            GpuResourceAffinity? currentAffinity = (scope as IGpuResourceAffinityProvider)?.Affinity;
            if (_affinity is { } previous && currentAffinity is { } current && previous != current)
            {
                SurfaceInvalidated = true;
                return null;
            }

            _affinity ??= currentAffinity;
            _renderer.Render(scene, pixelWidth, pixelHeight);
            scope.Flush();
            _surface.MarkExternalContentChanged();
            return _image;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return null;
        }
    }

    private void ReleaseSurfaceResources()
    {
        bool contextCurrent = GlContext.IsCurrent();

        if (_surface is not null && _renderer is not null)
        {
            if (contextCurrent)
            {
                try
                {
                    using IExternalGpuWriteScope scope = _surface.BeginExternalWrite();
                    uint framebuffer = (uint)scope.NativeAlternateHandle;
                    _renderer.DeleteDepthAttachment(framebuffer, _depthRenderbuffer);
                    _renderer.Dispose();
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                }
            }
            // Without a current context the GL names are reclaimed with the context; the surface
            // and image below are still disposed through MewUI's own ownership rules.
        }

        _depthRenderbuffer = 0;
        _renderer = null;

        _image?.Dispose();
        _image = null;

        _surface?.Dispose();
        _surface = null;

        _pixelWidth = 0;
        _pixelHeight = 0;
        _affinity = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleaseSurfaceResources();
    }
}
