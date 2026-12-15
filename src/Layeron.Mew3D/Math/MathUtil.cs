using System.Numerics;

using Aprillz.MewUI;

namespace Layeron.Mew3D;

internal static class MathUtil
{
    /// <summary>
    /// Right-handed perspective projection with the OpenGL clip-space convention
    /// (z in [-1, 1]). Matrices follow System.Numerics's row-vector convention.
    /// </summary>
    public static Matrix4x4 CreatePerspectiveFov(float fovYRadians, float aspectRatio, float nearPlane, float farPlane)
    {
        float f = 1f / MathF.Tan(fovYRadians * 0.5f);
        float range = nearPlane - farPlane;
        return new Matrix4x4(
            f / aspectRatio, 0f, 0f, 0f,
            0f, f, 0f, 0f,
            0f, 0f, (farPlane + nearPlane) / range, -1f,
            0f, 0f, (2f * farPlane * nearPlane) / range, 0f);
    }

    /// <summary>
    /// Normal matrix for a row-vector world matrix: transpose(inverse(world)). Upload it to GLSL
    /// with transpose=false; GLSL then receives inverse(world), which is the column-vector normal matrix.
    /// </summary>
    public static Matrix4x4 CreateNormalMatrix(Matrix4x4 world)
    {
        if (!Matrix4x4.Invert(world, out var inverse))
        {
            return Matrix4x4.Identity;
        }

        return Matrix4x4.Transpose(inverse);
    }

    public static Vector3 NormalizeOr(Vector3 value, Vector3 fallback)
    {
        float lengthSquared = value.LengthSquared();
        return lengthSquared > 1e-12f ? value / MathF.Sqrt(lengthSquared) : fallback;
    }

    public static Vector3 ToVector3(Color color) => new(color.R / 255f, color.G / 255f, color.B / 255f);

    public static Vector3 SrgbToLinear(Vector3 srgb)
    {
        return new Vector3(
            MathF.Pow(Math.Clamp(srgb.X, 0f, 1f), 2.2f),
            MathF.Pow(Math.Clamp(srgb.Y, 0f, 1f), 2.2f),
            MathF.Pow(Math.Clamp(srgb.Z, 0f, 1f), 2.2f));
    }

    public static Vector3 LinearToSrgb(Vector3 linear)
    {
        return new Vector3(
            PowApprox(linear.X),
            PowApprox(linear.Y),
            PowApprox(linear.Z));
    }

    private static float PowApprox(float value)
    {
        value = MathF.Max(value, 0f);
        // pow(value, 1/2.2). MathF.Pow is accurate enough at the per-pixel cost here.
        return MathF.Pow(value, 1f / 2.2f);
    }
}
