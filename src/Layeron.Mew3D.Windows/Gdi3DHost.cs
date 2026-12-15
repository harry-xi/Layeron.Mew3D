using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Gdi;

namespace Layeron.Mew3D.Windows;

/// <summary>
/// GDI host: a hidden WGL context renders into an FBO, then <c>glReadPixels</c> copies the frame
/// into a top-down DIB section that GDI BitBlts directly. GPU rendering with one synchronous
/// readback per frame; there is no GPU sampling path in GDI.
/// </summary>
internal sealed class Gdi3DHost : IMew3DSurfaceHost
{
    private readonly GdiGraphicsFactory _factory;

    private WglContext? _context;
    private Gl3DRenderer? _renderer;
    private uint _glTexture;
    private uint _glFramebuffer;
    private uint _glDepth;
    private nint _dibHandle;
    private nint _dibBits;
    private byte[]? _flipRow;
    private IImage? _image;
    private int _width;
    private int _height;
    private bool _disposed;

    public Gdi3DHost(GdiGraphicsFactory factory)
    {
        _factory = factory;
    }

    public string Description => "GPU readback (Mew3D GL FBO -> glReadPixels -> DIB -> GDI)";
    public string? LastError { get; private set; }
    public bool SurfaceInvalidated => false;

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

        ReleaseSurfaceResources();

        try
        {
            EnsureBootstrap();
            _context!.MakeCurrent();

            Gl.GenTexture(out _glTexture);
            if (_glTexture == 0)
            {
                throw new InvalidOperationException("glGenTextures returned 0.");
            }

            Gl.BindTexture(Gl.GL_TEXTURE_2D, _glTexture);
            Gl.TexImage2D(Gl.GL_TEXTURE_2D, 0, (int)Gl.GL_RGBA8,
                pixelWidth, pixelHeight, 0, Gl.GL_BGRA, Gl.GL_UNSIGNED_BYTE, 0);
            Gl.TexParameteri(Gl.GL_TEXTURE_2D, Gl.GL_TEXTURE_MIN_FILTER, (int)Gl.GL_LINEAR);
            Gl.TexParameteri(Gl.GL_TEXTURE_2D, Gl.GL_TEXTURE_MAG_FILTER, (int)Gl.GL_LINEAR);
            Gl.TexParameteri(Gl.GL_TEXTURE_2D, Gl.GL_TEXTURE_WRAP_S, (int)Gl.GL_CLAMP_TO_EDGE);
            Gl.TexParameteri(Gl.GL_TEXTURE_2D, Gl.GL_TEXTURE_WRAP_T, (int)Gl.GL_CLAMP_TO_EDGE);

            Gl.GenFramebuffer(out _glFramebuffer);
            Gl.BindFramebuffer(Gl.GL_FRAMEBUFFER, _glFramebuffer);
            Gl.FramebufferTexture2D(Gl.GL_FRAMEBUFFER, Gl.GL_COLOR_ATTACHMENT0,
                Gl.GL_TEXTURE_2D, _glTexture, 0);

            _glDepth = _renderer!.CreateDepthAttachment(_glFramebuffer, pixelWidth, pixelHeight, out bool complete);
            if (!complete)
            {
                throw new InvalidOperationException("The GDI readback framebuffer is incomplete after attaching depth.");
            }

            Gl.BindFramebuffer(Gl.GL_FRAMEBUFFER, 0);
            Gl.BindTexture(Gl.GL_TEXTURE_2D, 0);

            AllocateDib(pixelWidth, pixelHeight);
            _image = _factory.CreateImageOverDibSection(pixelWidth, pixelHeight, _dibHandle, _dibBits);
            if (_image is null)
            {
                throw new InvalidOperationException("GDI could not wrap the readback DIB section.");
            }

            _factory.SetImageOpaque(_image, true);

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

    public IImage? Paint(Scene scene, int pixelWidth, int pixelHeight)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_context is null || _renderer is null || _image is null || _dibBits == 0)
        {
            return null;
        }

        try
        {
            _context.MakeCurrent();

            Gl.BindFramebuffer(Gl.GL_FRAMEBUFFER, _glFramebuffer);
            Gl.Viewport(0, 0, pixelWidth, pixelHeight);
            _renderer.Render(scene, pixelWidth, pixelHeight);

            // The FBO is bottom-up and the DIB is top-down, so flip after the readback.
            Gl.BindFramebuffer(Gl.GL_FRAMEBUFFER, _glFramebuffer);
            Gl.PixelStorei(Gl.GL_PACK_ALIGNMENT, 4);
            Gl.ReadPixels(0, 0, pixelWidth, pixelHeight,
                Gl.GL_BGRA, Gl.GL_UNSIGNED_INT_8_8_8_8_REV, _dibBits);
            Gl.BindFramebuffer(Gl.GL_FRAMEBUFFER, 0);

            FlipVertically(_dibBits, pixelWidth, pixelHeight);
            _factory.MarkExternalImageBitsChanged(_image);

            LastError = null;
            return _image;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return null;
        }
    }

    private void EnsureBootstrap()
    {
        _context ??= WglContext.Create();
        _context.MakeCurrent();

        if (_renderer is null)
        {
            _renderer = new Gl3DRenderer();
            _renderer.Initialize();
        }
    }

    private void AllocateDib(int width, int height)
    {
        var info = DibInterop.Create32bppTopDown(width, height);
        nint screenDc = DibInterop.GetDC(0);
        try
        {
            _dibHandle = DibInterop.CreateDIBSection(screenDc, ref info, DibInterop.DIB_RGB_COLORS, out _dibBits, 0, 0);
        }
        finally
        {
            DibInterop.ReleaseDC(0, screenDc);
        }

        if (_dibHandle == 0 || _dibBits == 0)
        {
            throw new InvalidOperationException("CreateDIBSection failed for the GDI 3D readback sink.");
        }
    }

    private unsafe void FlipVertically(nint bits, int width, int height)
    {
        int stride = width * 4;
        if (stride <= 0 || height <= 1)
        {
            return;
        }

        if (_flipRow is null || _flipRow.Length < stride)
        {
            _flipRow = new byte[stride];
        }

        byte* destination = (byte*)bits;
        fixed (byte* temporary = _flipRow)
        {
            for (int y = 0; y < height / 2; y++)
            {
                byte* top = destination + (y * stride);
                byte* bottom = destination + ((height - 1 - y) * stride);
                Buffer.MemoryCopy(top, temporary, stride, stride);
                Buffer.MemoryCopy(bottom, top, stride, stride);
                Buffer.MemoryCopy(temporary, bottom, stride, stride);
            }
        }
    }

    private void ReleaseSurfaceResources()
    {
        bool hasContext = _context is not null;
        if (hasContext)
        {
            try
            {
                _context!.MakeCurrent();
            }
            catch
            {
                hasContext = false;
            }
        }

        if (hasContext)
        {
            try
            {
                _image?.Dispose();
                _image = null;

                _renderer?.Dispose();
                _renderer = null;

                if (_glFramebuffer != 0)
                {
                    Gl.DeleteFramebuffer(_glFramebuffer);
                    _glFramebuffer = 0;
                }

                if (_glDepth != 0)
                {
                    Gl.DeleteRenderbuffer(_glDepth);
                    _glDepth = 0;
                }

                if (_glTexture != 0)
                {
                    Gl.DeleteTexture(_glTexture);
                    _glTexture = 0;
                }
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
        }
        else
        {
            _image?.Dispose();
            _image = null;
            _renderer = null;
            _glFramebuffer = 0;
            _glDepth = 0;
            _glTexture = 0;
        }

        if (_dibHandle != 0)
        {
            DibInterop.DeleteObject(_dibHandle);
            _dibHandle = 0;
            _dibBits = 0;
        }

        _width = 0;
        _height = 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleaseSurfaceResources();
        _context?.Dispose();
        _context = null;
    }
}
