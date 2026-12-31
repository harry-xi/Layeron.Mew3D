using System.Diagnostics;

using Aprillz.MewUI.Rendering;

namespace Layeron.Mew3D.Windows;

/// <summary>
/// Shared lifecycle for the Windows hosts that render with a private hidden WGL context. The
/// context and <see cref="Gl3DRenderer"/> (shader programs plus uploaded mesh buffers) live for the
/// lifetime of the host, so resizing only recreates the size-dependent color/depth targets and not
/// the renderer. GL objects are only created or deleted while this host's own context is current.
/// </summary>
internal abstract class Wgl3DHostBase : IMew3DSurfaceHost
{
    private readonly string _description;
    private WglContext? _context;
    private Gl3DRenderer? _renderer;
    private uint _glTexture;
    private uint _glFramebuffer;
    private uint _glDepth;
    private IImage? _image;
    private int _width;
    private int _height;
    private bool _disposed;

    protected Wgl3DHostBase(string description)
    {
        _description = description;
    }

    public string Description => _description;
    public string? LastError { get; protected set; }
    public bool SurfaceInvalidated => false;

    protected WglContext? Context => _context;
    protected Gl3DRenderer? Renderer => _renderer;
    protected IImage? Image { get => _image; set => _image = value; }
    protected uint GlTexture { get => _glTexture; set => _glTexture = value; }
    protected uint GlFramebuffer { get => _glFramebuffer; set => _glFramebuffer = value; }
    protected uint GlDepth { get => _glDepth; set => _glDepth = value; }
    protected bool IsDisposed => _disposed;

    public abstract IImage? Paint(Scene scene, int pixelWidth, int pixelHeight);

    public bool EnsureSurface(int pixelWidth, int pixelHeight)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (pixelWidth <= 0 || pixelHeight <= 0)
        {
            return false;
        }

        if (_image is not null && pixelWidth == _width && pixelHeight == _height)
        {
            return true;
        }

        // Only the size-dependent targets are released here; the context and its renderer (and
        // therefore every uploaded mesh buffer) survive a resize.
        ReleaseSurfaceResources();

        try
        {
            EnsureBootstrap();
            _context!.MakeCurrent();
            AllocateSurface(pixelWidth, pixelHeight);
            if (_image is null)
            {
                throw new InvalidOperationException("The 3D surface host did not create an image.");
            }

            _width = pixelWidth;
            _height = pixelHeight;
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

    /// <summary>Allocates the color target and framebuffer for the given size in the current context.</summary>
    protected abstract void AllocateSurface(int pixelWidth, int pixelHeight);

    protected void EnsureBootstrap()
    {
        if (_context is null)
        {
            WglContext context = WglContext.Create();
            try
            {
                OnContextCreated(context);
            }
            catch
            {
                context.Dispose();
                throw;
            }

            _context = context;
        }

        _context.MakeCurrent();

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
    }

    /// <summary>Called once with the newly created context current, before the renderer is created.</summary>
    protected virtual void OnContextCreated(WglContext context)
    {
    }

    /// <summary>
    /// Creates the framebuffer, attaches the current <see cref="GlTexture"/> as its color target and
    /// adds a depth renderbuffer of the requested size. Leaves the new framebuffer bound.
    /// </summary>
    protected void CreateFramebufferWithDepth(int pixelWidth, int pixelHeight, string incompleteMessage)
    {
        Gl.GenFramebuffer(out uint framebuffer);
        GlFramebuffer = framebuffer;
        if (framebuffer == 0)
        {
            throw new InvalidOperationException("glGenFramebuffers returned 0.");
        }

        Gl.BindFramebuffer(Gl.GL_FRAMEBUFFER, framebuffer);
        Gl.FramebufferTexture2D(Gl.GL_FRAMEBUFFER, Gl.GL_COLOR_ATTACHMENT0, Gl.GL_TEXTURE_2D, GlTexture, 0);

        GlDepth = _renderer!.CreateDepthAttachment(
            framebuffer, pixelWidth, pixelHeight, out bool complete, out string? glError);
        if (glError is not null || !complete)
        {
            throw new InvalidOperationException(glError ?? incompleteMessage);
        }
    }

    protected void ReleaseSurfaceResources()
    {
        bool contextCurrent = TryMakeContextCurrent();
        if (_context is not null && !contextCurrent)
        {
            Debug.WriteLine("[Mew3D] The WGL host context could not be made current while releasing surface resources.");
        }

        try
        {
            _image?.Dispose();
            _image = null;

            OnReleaseGlResources(contextCurrent);

            if (contextCurrent)
            {
                if (_glFramebuffer != 0)
                {
                    Gl.DeleteFramebuffer(_glFramebuffer);
                }

                if (_glDepth != 0)
                {
                    Gl.DeleteRenderbuffer(_glDepth);
                }

                if (_glTexture != 0)
                {
                    Gl.DeleteTexture(_glTexture);
                }
            }
            else if (_glFramebuffer != 0 || _glDepth != 0 || _glTexture != 0)
            {
                // GL names cannot be deleted safely when no context is current (deleting them in a
                // different context could hit unrelated objects). They stay alive until this host's
                // WGL context is destroyed, at which point the driver reclaims them; that leak is
                // bounded by the host lifetime and only happens if the context is lost/broken.
                Debug.WriteLine(
                    "[Mew3D] GL surface names were released without a current context; they will be reclaimed when the WGL context is destroyed.");
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
        finally
        {
            _glFramebuffer = 0;
            _glDepth = 0;
            _glTexture = 0;
            OnReleasePlatformResources();
            _width = 0;
            _height = 0;
        }
    }

    /// <summary>Releases any GL object owned by the subclass (for example a WGL interop registration).</summary>
    protected virtual void OnReleaseGlResources(bool contextCurrent)
    {
    }

    /// <summary>Releases non-GL platform resources (D3D texture, DIB section) for the surface.</summary>
    protected virtual void OnReleasePlatformResources()
    {
    }

    protected virtual void OnBeforeContextDisposed()
    {
    }

    private bool TryMakeContextCurrent()
    {
        if (_context is null)
        {
            return false;
        }

        try
        {
            _context.MakeCurrent();
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine("[Mew3D] MakeCurrent failed while releasing surface resources: " + ex.Message);
            return false;
        }
    }

    private void DisposeRenderer()
    {
        if (_renderer is null)
        {
            return;
        }

        try
        {
            _context?.MakeCurrent();
        }
        catch (Exception ex)
        {
            Debug.WriteLine("[Mew3D] MakeCurrent failed while disposing the renderer: " + ex.Message);
        }

        try
        {
            // Gl3DRenderer verifies its own context before issuing GL deletes.
            _renderer.Dispose();
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }

        _renderer = null;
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
        OnBeforeContextDisposed();

        try
        {
            _context?.Dispose();
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }

        _context = null;
    }
}
