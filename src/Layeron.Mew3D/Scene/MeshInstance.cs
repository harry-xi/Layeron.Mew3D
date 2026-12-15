using System.Numerics;

namespace Layeron.Mew3D;

/// <summary>
/// One mesh placed in a <see cref="Scene"/>.
/// </summary>
public sealed class MeshInstance
{
    /// <summary>Creates an instance with an identity transform and a white tint.</summary>
    public MeshInstance(Mesh mesh)
        : this(mesh, Vector3.One)
    {
    }

    /// <summary>Creates an instance with an identity transform and the given tint.</summary>
    public MeshInstance(Mesh mesh, Vector3 tint)
    {
        Mesh = mesh ?? throw new ArgumentNullException(nameof(mesh));
        Tint = tint;
    }

    /// <summary>Gets the mesh this instance draws.</summary>
    public Mesh Mesh { get; }

    /// <summary>Gets or sets the object-to-world transform.</summary>
    public Matrix4x4 Transform { get; set; } = Matrix4x4.Identity;

    /// <summary>Gets or sets the sRGB color multiplied into every vertex.</summary>
    public Vector3 Tint { get; set; }

    /// <summary>Gets or sets whether the instance is drawn.</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Sets the transform from position, rotation and scale (applied scale, then rotation, then translation).</summary>
    public MeshInstance SetTransform(Vector3 position, Quaternion? rotation = null, Vector3? scale = null)
    {
        Transform = Matrix4x4.CreateScale(scale ?? Vector3.One)
            * Matrix4x4.CreateFromQuaternion(rotation ?? Quaternion.Identity)
            * Matrix4x4.CreateTranslation(position);
        return this;
    }

    /// <summary>Sets the transform from a position and a yaw/pitch/roll rotation in degrees.</summary>
    public MeshInstance SetTransform(Vector3 position, Vector3 rotationDegrees, Vector3? scale = null)
    {
        var rotation = Quaternion.CreateFromYawPitchRoll(
            rotationDegrees.Y * (MathF.PI / 180f),
            rotationDegrees.X * (MathF.PI / 180f),
            rotationDegrees.Z * (MathF.PI / 180f));
        return SetTransform(position, rotation, scale);
    }
}
