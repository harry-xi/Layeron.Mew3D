using System.Numerics;

namespace Layeron.Mew3D;

/// <summary>
/// Built-in triangle meshes. Every primitive is generated in a right-handed coordinate system
/// with counter-clockwise front faces when viewed from outside; the ground helpers are two-sided.
/// </summary>
public static class MeshPrimitives
{
    /// <summary>Creates an axis-aligned cube centered on the origin.</summary>
    public static Mesh CreateCube(float size = 1f, Vector3? color = null, string? name = "Cube")
    {
        float h = MathF.Max(size, 1e-4f) * 0.5f;
        Vector3 c = color ?? Vector3.One;
        var b = new MeshBuilder();

        AddFace(b, new Vector3(1, 0, 0) * h,
            new Vector3(h, -h, -h), new Vector3(h, h, -h), new Vector3(h, h, h), new Vector3(h, -h, h), c);
        AddFace(b, new Vector3(-1, 0, 0) * h,
            new Vector3(-h, -h, h), new Vector3(-h, h, h), new Vector3(-h, h, -h), new Vector3(-h, -h, -h), c);
        AddFace(b, new Vector3(0, 1, 0) * h,
            new Vector3(-h, h, -h), new Vector3(-h, h, h), new Vector3(h, h, h), new Vector3(h, h, -h), c);
        AddFace(b, new Vector3(0, -1, 0) * h,
            new Vector3(-h, -h, h), new Vector3(-h, -h, -h), new Vector3(h, -h, -h), new Vector3(h, -h, h), c);
        AddFace(b, new Vector3(0, 0, 1) * h,
            new Vector3(-h, -h, h), new Vector3(h, -h, h), new Vector3(h, h, h), new Vector3(-h, h, h), c);
        AddFace(b, new Vector3(0, 0, -1) * h,
            new Vector3(h, -h, -h), new Vector3(-h, -h, -h), new Vector3(-h, h, -h), new Vector3(h, h, -h), c);

        return b.Build(name, twoSided: false, orientOutward: true);
    }

    /// <summary>Creates a UV sphere centered on the origin.</summary>
    public static Mesh CreateSphere(float radius = 1f, int slices = 40, int stacks = 24, Vector3? color = null, string? name = "Sphere")
    {
        radius = MathF.Max(radius, 1e-4f);
        slices = Math.Max(slices, 3);
        stacks = Math.Max(stacks, 2);
        Vector3 c = color ?? Vector3.One;
        var b = new MeshBuilder();

        for (int stack = 0; stack <= stacks; stack++)
        {
            float v = stack / (float)stacks;
            float theta = v * MathF.PI;
            float sinTheta = MathF.Sin(theta);
            float cosTheta = MathF.Cos(theta);

            for (int slice = 0; slice <= slices; slice++)
            {
                float u = slice / (float)slices;
                float phi = u * MathF.Tau;
                var normal = new Vector3(sinTheta * MathF.Cos(phi), cosTheta, sinTheta * MathF.Sin(phi));
                b.AddVertex(normal * radius, normal, c);
            }
        }

        int row = slices + 1;
        for (int stack = 0; stack < stacks; stack++)
        {
            for (int slice = 0; slice < slices; slice++)
            {
                int a = stack * row + slice;
                int b0 = a + 1;
                int c0 = (stack + 1) * row + slice;
                int d = c0 + 1;
                b.AddTriangle(a, c0, b0);
                b.AddTriangle(b0, c0, d);
            }
        }

        return b.Build(name, twoSided: false, orientOutward: true);
    }

    /// <summary>Creates a horizontal plane centered on the origin, facing up.</summary>
    public static Mesh CreatePlane(float size = 10f, Vector3? color = null, string? name = "Plane")
    {
        float h = MathF.Max(size, 1e-4f) * 0.5f;
        Vector3 c = color ?? Vector3.One;
        var b = new MeshBuilder();
        var up = Vector3.UnitY;
        int a = b.AddVertex(new Vector3(-h, 0, -h), up, c);
        int b0 = b.AddVertex(new Vector3(-h, 0, h), up, c);
        int c0 = b.AddVertex(new Vector3(h, 0, h), up, c);
        int d = b.AddVertex(new Vector3(h, 0, -h), up, c);
        b.AddQuad(a, b0, c0, d);
        return b.Build(name, twoSided: true);
    }

    /// <summary>Creates a grid of thin quads on the XZ plane, useful as a ground reference.</summary>
    public static Mesh CreateGrid(float extent = 10f, int divisions = 10, float lineWidth = 0.02f, Vector3? color = null, string? name = "Grid")
    {
        extent = MathF.Max(extent, 0.001f);
        divisions = Math.Max(divisions, 1);
        float half = extent * 0.5f;
        float w = MathF.Max(lineWidth, 0.0005f) * 0.5f;
        Vector3 c = color ?? new Vector3(0.35f, 0.42f, 0.55f);
        var b = new MeshBuilder();
        var up = Vector3.UnitY;

        for (int i = 0; i <= divisions; i++)
        {
            float t = -half + extent * (i / (float)divisions);

            // Line along X at z = t.
            int a = b.AddVertex(new Vector3(-half, 0, t - w), up, c);
            int b0 = b.AddVertex(new Vector3(-half, 0, t + w), up, c);
            int c0 = b.AddVertex(new Vector3(half, 0, t + w), up, c);
            int d = b.AddVertex(new Vector3(half, 0, t - w), up, c);
            b.AddQuad(a, b0, c0, d);

            // Line along Z at x = t.
            int e = b.AddVertex(new Vector3(t - w, 0, -half), up, c);
            int f = b.AddVertex(new Vector3(t - w, 0, half), up, c);
            int g = b.AddVertex(new Vector3(t + w, 0, half), up, c);
            int h = b.AddVertex(new Vector3(t + w, 0, -half), up, c);
            b.AddQuad(e, f, g, h);
        }

        return b.Build(name, twoSided: true);
    }

    /// <summary>Creates a torus lying in the XZ plane.</summary>
    public static Mesh CreateTorus(float majorRadius = 1f, float minorRadius = 0.35f,
        int majorSegments = 48, int minorSegments = 24, Vector3? color = null, string? name = "Torus")
    {
        majorRadius = MathF.Max(majorRadius, 1e-4f);
        minorRadius = MathF.Max(minorRadius, 1e-4f);
        majorSegments = Math.Max(majorSegments, 3);
        minorSegments = Math.Max(minorSegments, 3);
        Vector3 c = color ?? Vector3.One;
        var b = new MeshBuilder();

        for (int i = 0; i <= majorSegments; i++)
        {
            float phi = MathF.Tau * i / majorSegments;
            float cosPhi = MathF.Cos(phi);
            float sinPhi = MathF.Sin(phi);

            for (int j = 0; j <= minorSegments; j++)
            {
                float theta = MathF.Tau * j / minorSegments;
                float cosTheta = MathF.Cos(theta);
                float sinTheta = MathF.Sin(theta);

                var normal = new Vector3(cosTheta * cosPhi, sinTheta, cosTheta * sinPhi);
                var center = new Vector3(majorRadius * cosPhi, 0f, majorRadius * sinPhi);
                b.AddVertex(center + normal * minorRadius, normal, c);
            }
        }

        int row = minorSegments + 1;
        for (int i = 0; i < majorSegments; i++)
        {
            for (int j = 0; j < minorSegments; j++)
            {
                int a = i * row + j;
                int b0 = (i + 1) * row + j;
                int c0 = b0 + 1;
                int d = a + 1;
                b.AddTriangle(a, b0, d);
                b.AddTriangle(d, b0, c0);
            }
        }

        return b.Build(name, twoSided: false, orientOutward: true);
    }

    /// <summary>Creates a vertical cylinder centered on the origin, with caps.</summary>
    public static Mesh CreateCylinder(float radius = 0.5f, float height = 1f, int segments = 32, Vector3? color = null, string? name = "Cylinder")
    {
        radius = MathF.Max(radius, 1e-4f);
        float half = MathF.Max(height, 1e-4f) * 0.5f;
        segments = Math.Max(segments, 3);
        Vector3 c = color ?? Vector3.One;
        var b = new MeshBuilder();

        for (int i = 0; i <= segments; i++)
        {
            float phi = MathF.Tau * i / segments;
            float x = MathF.Cos(phi);
            float z = MathF.Sin(phi);
            b.AddVertex(new Vector3(radius * x, -half, radius * z), new Vector3(x, 0, z), c);
            b.AddVertex(new Vector3(radius * x, half, radius * z), new Vector3(x, 0, z), c);
        }

        for (int i = 0; i < segments; i++)
        {
            int a = i * 2;
            int b0 = a + 1;
            int c0 = a + 2;
            int d = a + 3;
            b.AddTriangle(a, c0, b0);
            b.AddTriangle(b0, c0, d);
        }

        int bottomCenter = b.AddVertex(new Vector3(0, -half, 0), -Vector3.UnitY, c);
        int topCenter = b.AddVertex(new Vector3(0, half, 0), Vector3.UnitY, c);
        for (int i = 0; i < segments; i++)
        {
            float p0 = MathF.Tau * i / segments;
            float p1 = MathF.Tau * (i + 1) / segments;
            int bottomA = b.AddVertex(new Vector3(radius * MathF.Cos(p0), -half, radius * MathF.Sin(p0)), -Vector3.UnitY, c);
            int bottomB = b.AddVertex(new Vector3(radius * MathF.Cos(p1), -half, radius * MathF.Sin(p1)), -Vector3.UnitY, c);
            b.AddTriangle(bottomCenter, bottomB, bottomA);

            int topA = b.AddVertex(new Vector3(radius * MathF.Cos(p0), half, radius * MathF.Sin(p0)), Vector3.UnitY, c);
            int topB = b.AddVertex(new Vector3(radius * MathF.Cos(p1), half, radius * MathF.Sin(p1)), Vector3.UnitY, c);
            b.AddTriangle(topCenter, topA, topB);
        }

        return b.Build(name, twoSided: false, orientOutward: true);
    }

    private static void AddFace(MeshBuilder builder, Vector3 normal,
        Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 color)
    {
        int a = builder.AddVertex(p0, normal, color);
        int b = builder.AddVertex(p1, normal, color);
        int c = builder.AddVertex(p2, normal, color);
        int d = builder.AddVertex(p3, normal, color);
        builder.AddQuad(a, b, c, d);
    }
}
