using System.Runtime.InteropServices;

namespace Layeron.Mew3D.Windows;

/// <summary>
/// A hidden Win32 window and WGL context used by the Direct2D/GDI hosts. MewUI's MewVG backend
/// owns its own context; these hosts create a private one so they work regardless of the active
/// UI backend.
/// </summary>
internal sealed unsafe partial class WglContext : IDisposable
{
    private nint _previousDc;
    private nint _previousContext;

    private WglContext(nint hwnd, nint hdc, nint context, nint previousDc, nint previousContext)
    {
        Hwnd = hwnd;
        Hdc = hdc;
        Context = context;
        _previousDc = previousDc;
        _previousContext = previousContext;
    }

    public nint Hwnd { get; }
    public nint Hdc { get; }
    public nint Context { get; }

    /// <summary>Gets whether this exact WGL context is current on the calling thread.</summary>
    public bool IsCurrent => Context != 0 && WglGetCurrentContext() == Context;

    public static WglContext Create()
    {
        nint hwnd = CreateWindowExW(
            dwExStyle: 0, lpClassName: "STATIC", lpWindowName: null,
            dwStyle: WS_POPUP, X: 0, Y: 0, nWidth: 1, nHeight: 1,
            hWndParent: 0, hMenu: 0, hInstance: 0, lpParam: 0);
        if (hwnd == 0)
        {
            throw new InvalidOperationException("CreateWindowExW(STATIC) failed for the hidden Mew3D GL window.");
        }

        nint hdc = GetDC(hwnd);
        if (hdc == 0)
        {
            DestroyWindow(hwnd);
            throw new InvalidOperationException("GetDC failed on the hidden Mew3D GL window.");
        }

        var pfd = new PIXELFORMATDESCRIPTOR
        {
            nSize = (ushort)Marshal.SizeOf<PIXELFORMATDESCRIPTOR>(),
            nVersion = 1,
            dwFlags = PFD_DRAW_TO_WINDOW | PFD_SUPPORT_OPENGL | PFD_DOUBLEBUFFER,
            iPixelType = PFD_TYPE_RGBA,
            cColorBits = 32,
            cAlphaBits = 8,
            cDepthBits = 24,
            cStencilBits = 8,
            iLayerType = PFD_MAIN_PLANE,
        };

        int format = ChoosePixelFormat(hdc, pfd);
        if (format == 0 || !SetPixelFormat(hdc, format, pfd))
        {
            ReleaseDC(hwnd, hdc);
            DestroyWindow(hwnd);
            throw new InvalidOperationException("ChoosePixelFormat / SetPixelFormat failed for the hidden Mew3D GL context.");
        }

        nint context = WglCreateContext(hdc);
        if (context == 0)
        {
            ReleaseDC(hwnd, hdc);
            DestroyWindow(hwnd);
            throw new InvalidOperationException("wglCreateContext failed for the hidden Mew3D GL context.");
        }

        // Capture the caller's context before switching, so Dispose can restore it.
        nint previousDc = WglGetCurrentDC();
        nint previousContext = WglGetCurrentContext();

        if (!WglMakeCurrent(hdc, context))
        {
            WglDeleteContext(context);
            ReleaseDC(hwnd, hdc);
            DestroyWindow(hwnd);
            throw new InvalidOperationException("wglMakeCurrent failed for the hidden Mew3D GL context.");
        }

        return new WglContext(hwnd, hdc, context, previousDc, previousContext);
    }

    public void MakeCurrent()
    {
        if (!IsCurrent)
        {
            if (!WglMakeCurrent(Hdc, Context))
            {
                throw new InvalidOperationException("wglMakeCurrent failed for the hidden Mew3D GL context.");
            }
        }
    }

    public void Dispose()
    {
        if (Context == 0)
        {
            return;
        }

        if (IsCurrent)
        {
            if (_previousContext != 0)
            {
                WglMakeCurrent(_previousDc, _previousContext);
            }
            else
            {
                WglMakeCurrent(0, 0);
            }
        }

        WglDeleteContext(Context);
        ReleaseDC(Hwnd, Hdc);
        DestroyWindow(Hwnd);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PIXELFORMATDESCRIPTOR
    {
        public ushort nSize;
        public ushort nVersion;
        public uint dwFlags;
        public byte iPixelType;
        public byte cColorBits;
        public byte cRedBits, cRedShift, cGreenBits, cGreenShift, cBlueBits, cBlueShift;
        public byte cAlphaBits, cAlphaShift;
        public byte cAccumBits, cAccumRedBits, cAccumGreenBits, cAccumBlueBits, cAccumAlphaBits;
        public byte cDepthBits, cStencilBits, cAuxBuffers;
        public byte iLayerType;
        public byte bReserved;
        public uint dwLayerMask, dwVisibleMask, dwDamageMask;
    }

    public const uint PFD_DRAW_TO_WINDOW = 0x00000004;
    public const uint PFD_SUPPORT_OPENGL = 0x00000020;
    public const uint PFD_DOUBLEBUFFER = 0x00000001;
    public const byte PFD_TYPE_RGBA = 0;
    public const byte PFD_MAIN_PLANE = 0;
    public const uint WS_POPUP = 0x80000000;

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(
        uint dwExStyle, string lpClassName, string? lpWindowName,
        uint dwStyle, int X, int Y, int nWidth, int nHeight,
        nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

    [LibraryImport("user32.dll", EntryPoint = "GetDC")]
    private static partial nint GetDC(nint hWnd);

    [LibraryImport("user32.dll", EntryPoint = "ReleaseDC")]
    private static partial int ReleaseDC(nint hWnd, nint hDC);

    [LibraryImport("user32.dll", EntryPoint = "DestroyWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint hWnd);

    [LibraryImport("gdi32.dll", EntryPoint = "ChoosePixelFormat")]
    private static partial int ChoosePixelFormat(nint hdc, in PIXELFORMATDESCRIPTOR ppfd);

    [LibraryImport("gdi32.dll", EntryPoint = "SetPixelFormat")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetPixelFormat(nint hdc, int format, in PIXELFORMATDESCRIPTOR ppfd);

    [LibraryImport("opengl32.dll", EntryPoint = "wglCreateContext")]
    private static partial nint WglCreateContext(nint hdc);

    [LibraryImport("opengl32.dll", EntryPoint = "wglMakeCurrent")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WglMakeCurrent(nint hdc, nint hglrc);

    [LibraryImport("opengl32.dll", EntryPoint = "wglDeleteContext")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WglDeleteContext(nint hglrc);

    [LibraryImport("opengl32.dll", EntryPoint = "wglGetCurrentContext")]
    private static partial nint WglGetCurrentContext();

    [LibraryImport("opengl32.dll", EntryPoint = "wglGetCurrentDC")]
    private static partial nint WglGetCurrentDC();
}
