using System.Numerics;

using Aprillz.MewUI;

namespace Layeron.Mew3D;

/// <summary>
/// A camera, a list of mesh instances, and the lighting/environment settings used to draw them.
/// </summary>
public sealed class Scene
{
    private readonly List<MeshInstance> _instances = new();

    /// <summary>Gets or sets the camera.</summary>
    public Camera Camera { get; set; } = new();

    /// <summary>Gets the instances drawn by this scene.</summary>
    public IReadOnlyList<MeshInstance> Instances => _instances;

    /// <summary>Gets or sets the unit vector pointing from the scene toward the directional light.</summary>
    public Vector3 LightDirection { get; set; } = Vector3.Normalize(new Vector3(0.45f, 0.9f, 0.6f));

    /// <summary>Gets or sets the directional light color in sRGB.</summary>
    public Vector3 LightColor { get; set; } = Vector3.One;

    /// <summary>Gets or sets the ambient color in sRGB.</summary>
    public Vector3 AmbientColor { get; set; } = new(0.26f, 0.29f, 0.36f);

    /// <summary>Gets or sets the specular highlight strength.</summary>
    public float SpecularStrength { get; set; } = 0.35f;

    /// <summary>Gets or sets the Blinn-Phong specular exponent.</summary>
    public float Shininess { get; set; } = 48f;

    /// <summary>Gets or sets the top color of the background gradient in sRGB.</summary>
    public Color BackgroundTop { get; set; } = Color.FromRgb(18, 24, 43);

    /// <summary>Gets or sets the bottom color of the background gradient in sRGB.</summary>
    public Color BackgroundBottom { get; set; } = Color.FromRgb(52, 72, 112);

    /// <summary>Gets or sets the fog color in sRGB; usually close to the background color.</summary>
    public Vector3 FogColor { get; set; } = new(52f / 255f, 72f / 255f, 112f / 255f);

    /// <summary>Gets or sets the distance where fog starts.</summary>
    public float FogStart { get; set; } = 18f;

    /// <summary>Gets or sets the distance where fog fully replaces the object color.</summary>
    public float FogEnd { get; set; } = 55f;

    /// <summary>Gets or sets whether the background gradient is drawn; otherwise the bottom color is used as a solid clear color.</summary>
    public bool GradientBackground { get; set; } = true;

    /// <summary>Adds an instance and returns it.</summary>
    public MeshInstance Add(MeshInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        _instances.Add(instance);
        return instance;
    }

    /// <summary>Adds a mesh with a tint and optional transform and returns the new instance.</summary>
    public MeshInstance Add(Mesh mesh, Vector3? tint = null, Matrix4x4? transform = null)
    {
        var instance = new MeshInstance(mesh, tint ?? Vector3.One);
        if (transform is { } value)
        {
            instance.Transform = value;
        }

        _instances.Add(instance);
        return instance;
    }

    /// <summary>Removes every instance.</summary>
    public void Clear() => _instances.Clear();

    /// <summary>Removes an instance; returns true when it was present.</summary>
    public bool Remove(MeshInstance instance) => _instances.Remove(instance);

    /// <summary>Creates a new view/projection pair for the given aspect ratio.</summary>
    public (Matrix4x4 View, Matrix4x4 Projection) CreateCameraMatrices(float aspectRatio)
        => (Camera.CreateViewMatrix(), Camera.CreateProjectionMatrix(aspectRatio));
}
