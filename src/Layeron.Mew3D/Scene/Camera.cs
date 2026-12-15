using System.Numerics;

namespace Layeron.Mew3D;

/// <summary>
/// A right-handed perspective camera. Angles are in degrees, distances are in world units.
/// </summary>
public sealed class Camera
{
    /// <summary>Gets or sets the eye position in world space.</summary>
    public Vector3 Position { get; set; } = new(0f, 2.5f, 6f);

    /// <summary>Gets or sets the point the camera looks at.</summary>
    public Vector3 Target { get; set; } = new(0f, 0.8f, 0f);

    /// <summary>Gets or sets the up direction.</summary>
    public Vector3 Up { get; set; } = Vector3.UnitY;

    /// <summary>Gets or sets the vertical field of view in degrees.</summary>
    public float FieldOfView { get; set; } = 45f;

    /// <summary>Gets or sets the near clipping plane distance.</summary>
    public float NearPlane { get; set; } = 0.1f;

    /// <summary>Gets or sets the far clipping plane distance.</summary>
    public float FarPlane { get; set; } = 200f;

    /// <summary>Gets or sets the distance used by the built-in orbit controller.</summary>
    public float OrbitDistance { get; set; } = 7f;

    /// <summary>Gets or sets the orbit yaw in degrees. Used by the built-in orbit controller.</summary>
    public float OrbitYaw { get; set; } = 0f;

    /// <summary>Gets or sets the orbit pitch in degrees. Used by the built-in orbit controller.</summary>
    public float OrbitPitch { get; set; } = 18f;

    /// <summary>Gets or sets the orbit pivot the built-in controller rotates around.</summary>
    public Vector3 OrbitTarget { get; set; } = new(0f, 1f, 0f);

    /// <summary>
    /// Multiplies <see cref="OrbitDistance"/> by <paramref name="factor"/> and rebuilds the orbit
    /// position. Factors above 1 zoom out; factors below 1 zoom in. There is no fixed scene-unit
    /// cap, so the same control can navigate millimetre-scale and kilometre-scale models.
    /// </summary>
    public void Zoom(float factor)
    {
        if (!float.IsFinite(factor) || factor <= 0f)
        {
            return;
        }

        float distance = OrbitDistance * factor;
        if (!float.IsFinite(distance) || distance <= 0f)
        {
            return;
        }

        OrbitDistance = MathF.Max(distance, 1e-4f);
        ApplyOrbit();
    }

    /// <summary>Rebuilds <see cref="Position"/> and <see cref="Target"/> from the orbit angles.</summary>
    public void ApplyOrbit()
    {
        float yaw = OrbitYaw * (MathF.PI / 180f);
        float pitch = Math.Clamp(OrbitPitch, -89f, 89f) * (MathF.PI / 180f);
        float cosPitch = MathF.Cos(pitch);
        Target = OrbitTarget;
        Position = OrbitTarget + new Vector3(
            OrbitDistance * cosPitch * MathF.Sin(yaw),
            OrbitDistance * MathF.Sin(pitch),
            OrbitDistance * cosPitch * MathF.Cos(yaw));
    }

    /// <summary>Creates the view matrix, or identity when the target and eye coincide.</summary>
    public Matrix4x4 CreateViewMatrix()
    {
        if (Vector3.DistanceSquared(Position, Target) < 1e-10f)
        {
            return Matrix4x4.Identity;
        }

        return Matrix4x4.CreateLookAt(Position, Target, Up);
    }

    /// <summary>Creates an OpenGL-convention projection matrix (clip-space Z in [-1, 1]).</summary>
    public Matrix4x4 CreateProjectionMatrix(float aspectRatio)
    {
        float aspect = aspectRatio > 1e-6f ? aspectRatio : 1f;
        float fov = Math.Clamp(FieldOfView, 1f, 179f) * (MathF.PI / 180f);
        float near = MathF.Max(NearPlane, 1e-4f);
        float far = MathF.Max(FarPlane, near + 1e-3f);
        return MathUtil.CreatePerspectiveFov(fov, aspect, near, far);
    }
}
