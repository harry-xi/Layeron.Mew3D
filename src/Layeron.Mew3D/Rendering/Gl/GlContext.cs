using System.Runtime.InteropServices;

namespace Layeron.Mew3D;

/// <summary>Queries the desktop GL context owned by MewUI's MewVG backend.</summary>
internal static class GlContext
{
    public static bool IsCurrent()
    {
        if (OperatingSystem.IsWindows())
        {
            return WglGetCurrentContext() != 0;
        }

        if (OperatingSystem.IsLinux())
        {
            // GLX for window rendering, EGL for MewUI's surfaceless headless worker.
            return TryGlxGetCurrentContext() != 0 || TryEglGetCurrentContext() != 0;
        }

        return false;
    }

    public static nint GetCurrentContext()
    {
        if (OperatingSystem.IsWindows())
        {
            return WglGetCurrentContext();
        }

        if (OperatingSystem.IsLinux())
        {
            nint context = TryGlxGetCurrentContext();
            return context != 0 ? context : TryEglGetCurrentContext();
        }

        return 0;
    }

    private static bool s_glxUnavailable;

    private static nint TryGlxGetCurrentContext()
    {
        if (s_glxUnavailable)
        {
            return 0;
        }

        try
        {
            return GlxGetCurrentContext();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            s_glxUnavailable = true;
            return 0;
        }
    }

    private static bool s_eglUnavailable;

    private static nint TryEglGetCurrentContext()
    {
        if (s_eglUnavailable)
        {
            return 0;
        }

        try
        {
            return EglGetCurrentContext();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            s_eglUnavailable = true;
            return 0;
        }
    }

    public static string Describe()
    {
        if (!Gl.IsInitialized)
        {
            return "OpenGL (not initialized)";
        }

        string? version = Gl.GetString(Gl.GL_VERSION);
        string? renderer = Gl.GetString(Gl.GL_RENDERER);
        return $"OpenGL {version ?? "?"} / {renderer ?? "?"}";
    }

    [DllImport("opengl32.dll", EntryPoint = "wglGetCurrentContext")]
    private static extern nint WglGetCurrentContext();

    [DllImport("libGL.so.1", EntryPoint = "glXGetCurrentContext")]
    private static extern nint GlxGetCurrentContext();

    [DllImport("libEGL.so.1", EntryPoint = "eglGetCurrentContext")]
    private static extern nint EglGetCurrentContext();
}
