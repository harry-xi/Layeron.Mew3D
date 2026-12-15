using System.Numerics;

namespace Layeron.Mew3D;

/// <summary>
/// Compact vertex encodings used by <see cref="Mesh"/>. Quantized positions keep a per-axis scale and
/// bias; octahedral normals pack a unit vector into two 16-bit coordinates.
/// </summary>
public static class MeshEncoding
{
    /// <summary>
    /// Quantizes float positions to signed 16-bit coordinates. Positions are mapped into the
    /// symmetric range [-32767, 32767], so <c>position * scale + bias</c> reconstructs them.
    /// </summary>
    public static void QuantizePositions(
        ReadOnlySpan<float> positions,
        out short[] quantized,
        out Vector3 scale,
        out Vector3 bias)
    {
        if (positions.Length % 3 != 0)
        {
            throw new ArgumentException("Position data must contain three floats per vertex.", nameof(positions));
        }

        int vertexCount = positions.Length / 3;
        quantized = new short[positions.Length];

        if (vertexCount == 0)
        {
            scale = Vector3.One;
            bias = Vector3.Zero;
            return;
        }

        Vector3 min = new(float.MaxValue);
        Vector3 max = new(float.MinValue);
        for (int i = 0; i < positions.Length; i += 3)
        {
            var point = new Vector3(positions[i], positions[i + 1], positions[i + 2]);
            min = Vector3.Min(min, point);
            max = Vector3.Max(max, point);
        }

        Vector3 span = max - min;
        scale = new Vector3(
            span.X > 0f ? span.X / 65534f : 1f,
            span.Y > 0f ? span.Y / 65534f : 1f,
            span.Z > 0f ? span.Z / 65534f : 1f);
        bias = min + scale * 32767f;

        for (int i = 0; i < positions.Length; i += 3)
        {
            quantized[i] = Quantize(positions[i], scale.X, bias.X);
            quantized[i + 1] = Quantize(positions[i + 1], scale.Y, bias.Y);
            quantized[i + 2] = Quantize(positions[i + 2], scale.Z, bias.Z);
        }
    }

    /// <summary>Decodes one quantized position component.</summary>
    public static float DecodePosition(short value, float scale, float bias) => value * scale + bias;

    /// <summary>
    /// Encodes unit normals with the octahedral map. The result is two unsigned 16-bit values per
    /// vertex, ordered x then y, and decodes with <see cref="DecodeOctahedralNormal"/>.
    /// </summary>
    public static ushort[] EncodeOctahedralNormals(ReadOnlySpan<float> normals)
    {
        if (normals.Length % 3 != 0)
        {
            throw new ArgumentException("Normal data must contain three floats per vertex.", nameof(normals));
        }

        var encoded = new ushort[(normals.Length / 3) * 2];
        for (int i = 0, j = 0; i < normals.Length; i += 3, j += 2)
        {
            var normal = new Vector3(normals[i], normals[i + 1], normals[i + 2]);
            normal = MathUtil.NormalizeOr(normal, Vector3.UnitY);

            // Project the unit vector onto the octahedron (L1-normalized), then fold the lower
            // hemisphere into the square. sign(0) is +1 so the -Z pole is representable.
            float l1 = MathF.Abs(normal.X) + MathF.Abs(normal.Y) + MathF.Abs(normal.Z);
            var projected = l1 > 0f ? normal / l1 : Vector3.UnitZ;
            if (projected.Z < 0f)
            {
                projected = new Vector3(
                    (1f - MathF.Abs(projected.Y)) * (projected.X >= 0f ? 1f : -1f),
                    (1f - MathF.Abs(projected.X)) * (projected.Y >= 0f ? 1f : -1f),
                    projected.Z);
            }

            encoded[j] = EncodeOctahedralComponent(projected.X);
            encoded[j + 1] = EncodeOctahedralComponent(projected.Y);
        }

        return encoded;
    }

    /// <summary>Decodes two octahedral 16-bit components into a unit normal.</summary>
    public static Vector3 DecodeOctahedralNormal(ushort x, ushort y)
    {
        float ex = ToSigned(x);
        float ey = ToSigned(y);
        var normal = new Vector3(ex, ey, 1f - MathF.Abs(ex) - MathF.Abs(ey));

        float fold = MathF.Max(-normal.Z, 0f);
        normal.X += normal.X >= 0f ? -fold : fold;
        normal.Y += normal.Y >= 0f ? -fold : fold;
        return MathUtil.NormalizeOr(normal, Vector3.UnitZ);
    }

    private static short Quantize(float value, float scale, float bias)
    {
        float encoded = MathF.Round((value - bias) / scale);
        return (short)Math.Clamp(encoded, -32767f, 32767f);
    }

    private static ushort EncodeOctahedralComponent(float value)
    {
        float encoded = MathF.Round((value * 0.5f + 0.5f) * 65535f);
        return (ushort)Math.Clamp(encoded, 0f, 65535f);
    }

    private static float ToSigned(ushort value) => value * (2f / 65535f) - 1f;
}
