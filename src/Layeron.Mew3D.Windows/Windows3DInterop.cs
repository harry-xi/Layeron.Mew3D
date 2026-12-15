using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Direct2D;
using Aprillz.MewUI.Rendering.Gdi;

namespace Layeron.Mew3D.Windows;

/// <summary>
/// Registers the Direct2D and GDI 3D hosts with <see cref="Mew3DInterop"/>. Call this once at
/// startup after the corresponding graphics backend is registered. Without it, those backends have
/// no 3D host, and <see cref="Mew3DView"/> reports the backend as unavailable.
/// </summary>
public static class Windows3DInterop
{
    /// <summary>Registers the Windows providers; safe to call more than once.</summary>
    public static void Register()
    {
        Mew3DInterop.Register(new Direct2D3DHostProvider());
        Mew3DInterop.Register(new Gdi3DHostProvider());
    }

    /// <summary>Registers the Windows providers and returns <paramref name="builder"/> for chaining.</summary>
    public static ApplicationBuilder UseMew3DWindows(this ApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        Register();
        return builder;
    }

    private sealed class Direct2D3DHostProvider : IMew3DSurfaceHostProvider
    {
        public string BackendIdentifier => "Direct2D";

        public IMew3DSurfaceHost? TryCreateHost(IGraphicsFactory factory)
            => factory is Direct2DGraphicsFactory direct2D ? new Direct2D3DHost(direct2D) : null;
    }

    private sealed class Gdi3DHostProvider : IMew3DSurfaceHostProvider
    {
        public string BackendIdentifier => "Gdi";

        public IMew3DSurfaceHost? TryCreateHost(IGraphicsFactory factory)
            => factory is GdiGraphicsFactory gdi ? new Gdi3DHost(gdi) : null;
    }
}
