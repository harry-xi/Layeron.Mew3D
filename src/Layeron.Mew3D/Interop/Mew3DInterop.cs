using System.Collections.Concurrent;

using Aprillz.MewUI.Rendering;

namespace Layeron.Mew3D;

/// <summary>
/// A backend-specific surface host that renders a <see cref="Scene"/> into a backend-owned
/// or backend-imported target and returns the image the UI should draw.
/// </summary>
public interface IMew3DSurfaceHost : IDisposable
{
    /// <summary>Gets a human-readable description of the active path.</summary>
    string Description { get; }

    /// <summary>Gets the last error, or null when the host is healthy.</summary>
    string? LastError { get; }

    /// <summary>Gets whether the host's affinity changed and the surface must be recreated.</summary>
    bool SurfaceInvalidated { get; }

    /// <summary>Creates or resizes the target to the given device-pixel size; returns false when it cannot provide one.</summary>
    bool EnsureSurface(int pixelWidth, int pixelHeight);

    /// <summary>Renders the scene and returns the image to draw, or null on failure.</summary>
    IImage? Paint(Scene scene, int pixelWidth, int pixelHeight);
}

/// <summary>
/// Registers a surface host for one MewUI backend identifier. The Direct2D and GDI Windows
/// hosts are optional assemblies, mirroring the MewUI.Skia per-backend interop packages.
/// </summary>
public interface IMew3DSurfaceHostProvider
{
    /// <summary>Gets the backend identifier this provider bridges to, matching <see cref="IGraphicsFactory.Backend"/>.</summary>
    string BackendIdentifier { get; }

    /// <summary>Creates a host for <paramref name="factory"/>, or null when the factory is not compatible.</summary>
    IMew3DSurfaceHost? TryCreateHost(IGraphicsFactory factory);
}

/// <summary>
/// Process-wide registry of optional <see cref="IMew3DSurfaceHostProvider"/> instances, keyed by
/// MewUI backend identifier. Call a provider's <c>Register</c> entry point once at startup.
/// </summary>
public static class Mew3DInterop
{
    private static readonly ConcurrentDictionary<string, IMew3DSurfaceHostProvider> s_providers
        = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Registers or replaces the provider for its backend identifier.</summary>
    public static void Register(IMew3DSurfaceHostProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        s_providers[provider.BackendIdentifier] = provider;
    }

    /// <summary>Gets the provider registered for <paramref name="backendIdentifier"/>.</summary>
    public static bool TryResolve(string backendIdentifier, out IMew3DSurfaceHostProvider provider)
        => s_providers.TryGetValue(backendIdentifier, out provider!);
}
