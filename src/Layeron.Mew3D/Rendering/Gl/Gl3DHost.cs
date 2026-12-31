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
    private nint _context;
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
            if (!IsHostContextCurrent())
            {
                LastError = "The OpenGL context that created this Mew3D surface is not current on the render thread.";
                return false;
            }

            return true;
        }

        nint currentContext = GlContext.GetCurrentContext();
        if (currentContext == 0)
        {
            LastError = "No OpenGL context is current on the render thread.";
            return false;
        }

        if (_context != 0 && currentContext != _context)
        {
            LastError = "A different OpenGL context is current on the render thread; this Mew3D host owns its resources in another context.";
            return false;
        }

        ReleaseSurfaceResources();
        SurfaceInvalidated = false;
        _context = currentContext;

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

                if (_renderer is null)
                {
                    var renderer = new Gl3DRenderer();
                    try
                    {
                        renderer.Initialize();
                    }
                    catch
                    {
                        renderer.Dispose();
                        throw;
                    }

                    _renderer = renderer;
                }

                _depthRenderbuffer = _renderer.CreateDepthAttachment(
                    framebuffer, pixelWidth, pixelHeight, out bool complete, out string? glError);
                if (glError is not null || !complete)
                {
                    throw new InvalidOperationException(
                        glError ?? "The backend framebuffer is incomplete after attaching a depth buffer.");
                }

                _affinity = (scope as IGpuResourceAffinityProvider)?.Affinity;
            }

            if (Gl.CheckError("Gl3DHost.EnsureSurface") is { } surfaceError)
            {
                throw new InvalidOperationException(surfaceError);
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
            if (_renderer is null)
            {
                _context = 0;
            }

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
            if (!IsHostContextCurrent())
            {
                LastError = "The OpenGL context that owns this Mew3D surface is not current on the render thread.";
                SurfaceInvalidated = true;
                return null;
            }

            using IExternalGpuWriteScope scope = _surface.BeginExternalWrite();
            GpuResourceAffinity? currentAffinity = (scope as IGpuResourceAffinityProvider)?.Affinity;
            if (_affinity is { } previous && currentAffinity is { } current && previous != current)
            {
                SurfaceInvalidated = true;
                LastError = "The GPU resource affinity changed; the Mew3D surface must be recreated.";
                return null;
            }

            _affinity ??= currentAffinity;
            _renderer.Render(scene, pixelWidth, pixelHeight);
            scope.Flush();
            if (Gl.CheckError("Gl3DHost.Paint") is { } glError)
            {
                throw new InvalidOperationException(glError);
            }

            _surface.MarkExternalContentChanged();
            return _image;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return null;
        }
    }

    private bool IsHostContextCurrent()
        => _context != 0 ? GlContext.IsCurrent(_context) : GlContext.IsCurrent();

    private void ReleaseSurfaceResources()
    {
        bool contextCurrent = IsHostContextCurrent();

        if (_surface is not null && _renderer is not null && _depthRenderbuffer != 0)
        {
            if (contextCurrent)
            {
                try
                {
                    using IExternalGpuWriteScope scope = _surface.BeginExternalWrite();
                    uint framebuffer = (uint)scope.NativeAlternateHandle;
                    _renderer.DeleteDepthAttachment(framebuffer, _depthRenderbuffer);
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

        _image?.Dispose();
        _image = null;

        _surface?.Dispose();
        _surface = null;

        _pixelWidth = 0;
        _pixelHeight = 0;
        _affinity = null;
    }

    private void DisposeRenderer()
    {
        if (_renderer is null)
        {
            return;
        }

        if (IsHostContextCurrent())
        {
            try
            {
                _renderer.Dispose();
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
        }

        _renderer = null;
        _context = 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleaseSurfaceResources();
        DisposeRenderer();
    }
}
