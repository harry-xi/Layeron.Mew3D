using System.Runtime.InteropServices;

namespace Layeron.Mew3D;

/// <summary>Queries the desktop GL context owned by MewUI's MewVG backend.</summary>
internal static class GlContext
{
    public static bool IsCurrent() => GetCurrentContext() != 0;

    /// <summary>
    /// Returns whether the current thread's OpenGL context is exactly <paramref name="expectedContext"/>.
    /// Resource ownership must be checked against the context that created the objects, not just any
    /// context being current, because a process can interleave several WGL contexts on one thread.
    /// </summary>
    public static bool IsCurrent(nint expectedContext)
        => expectedContext != 0 && GetCurrentContext() == expectedContext;

    public static nint GetCurrentContext()
    {
        if (OperatingSystem.IsWindows())
        {
            return WglGetCurrentContext();
        }

        if (OperatingSystem.IsLinux())
        {
            // GLX for window rendering, EGL for MewUI's surfaceless headless worker.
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
