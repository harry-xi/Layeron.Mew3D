using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Gdi;

namespace Layeron.Mew3D.Windows;

/// <summary>
/// GDI host: a hidden WGL context renders into an FBO, then <c>glReadPixels</c> copies the frame
/// into a top-down DIB section that GDI BitBlts directly. GPU rendering with one synchronous
/// readback per frame; there is no GPU sampling path in GDI.
/// </summary>
internal sealed class Gdi3DHost : Wgl3DHostBase
{
    private readonly GdiGraphicsFactory _factory;

    private nint _dibHandle;
    private nint _dibBits;
    private byte[]? _flipRow;

    public Gdi3DHost(GdiGraphicsFactory factory)
        : base("GPU readback (Mew3D GL FBO -> glReadPixels -> DIB -> GDI)")
    {
        _factory = factory;
    }

    protected override void AllocateSurface(int pixelWidth, int pixelHeight)
    {
        Gl.GenTexture(out uint glTexture);
        GlTexture = glTexture;
        if (glTexture == 0)
        {
            throw new InvalidOperationException("glGenTextures returned 0.");
        }

        Gl.BindTexture(Gl.GL_TEXTURE_2D, glTexture);
        Gl.TexImage2D(Gl.GL_TEXTURE_2D, 0, (int)Gl.GL_RGBA8,
            pixelWidth, pixelHeight, 0, Gl.GL_BGRA, Gl.GL_UNSIGNED_BYTE, 0);
        Gl.TexParameteri(Gl.GL_TEXTURE_2D, Gl.GL_TEXTURE_MIN_FILTER, (int)Gl.GL_LINEAR);
        Gl.TexParameteri(Gl.GL_TEXTURE_2D, Gl.GL_TEXTURE_MAG_FILTER, (int)Gl.GL_LINEAR);
        Gl.TexParameteri(Gl.GL_TEXTURE_2D, Gl.GL_TEXTURE_WRAP_S, (int)Gl.GL_CLAMP_TO_EDGE);
        Gl.TexParameteri(Gl.GL_TEXTURE_2D, Gl.GL_TEXTURE_WRAP_T, (int)Gl.GL_CLAMP_TO_EDGE);

        CreateFramebufferWithDepth(
            pixelWidth, pixelHeight, "The GDI readback framebuffer is incomplete after attaching depth.");

        Gl.BindFramebuffer(Gl.GL_FRAMEBUFFER, 0);
        Gl.BindTexture(Gl.GL_TEXTURE_2D, 0);

        if (Gl.CheckError("Gdi3DHost.AllocateSurface") is { } surfaceError)
        {
            throw new InvalidOperationException(surfaceError);
        }

        AllocateDib(pixelWidth, pixelHeight);
        Image = _factory.CreateImageOverDibSection(pixelWidth, pixelHeight, _dibHandle, _dibBits);
        if (Image is null)
        {
            throw new InvalidOperationException("GDI could not wrap the readback DIB section.");
        }

        _factory.SetImageOpaque(Image, true);
    }

    public override IImage? Paint(Scene scene, int pixelWidth, int pixelHeight)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        WglContext? context = Context;
        Gl3DRenderer? renderer = Renderer;
        IImage? image = Image;
        if (context is null || renderer is null || image is null || _dibBits == 0)
        {
            return null;
        }

        try
        {
            context.MakeCurrent();

            Gl.BindFramebuffer(Gl.GL_FRAMEBUFFER, GlFramebuffer);
            Gl.Viewport(0, 0, pixelWidth, pixelHeight);
            renderer.Render(scene, pixelWidth, pixelHeight);

            // The FBO is bottom-up and the DIB is top-down, so flip after the readback.
            Gl.PixelStorei(Gl.GL_PACK_ALIGNMENT, 4);
            Gl.ReadPixels(0, 0, pixelWidth, pixelHeight,
                Gl.GL_BGRA, Gl.GL_UNSIGNED_INT_8_8_8_8_REV, _dibBits);
            Gl.BindFramebuffer(Gl.GL_FRAMEBUFFER, 0);
            if (Gl.CheckError("Gdi3DHost.Paint") is { } glError)
            {
                throw new InvalidOperationException(glError);
            }

            FlipVertically(_dibBits, pixelWidth, pixelHeight);
            _factory.MarkExternalImageBitsChanged(image);

            LastError = null;
            return image;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return null;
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

    protected override void OnReleasePlatformResources()
    {
        if (_dibHandle != 0)
        {
            DibInterop.DeleteObject(_dibHandle);
            _dibHandle = 0;
            _dibBits = 0;
        }
    }
}
