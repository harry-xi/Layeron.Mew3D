using System.Numerics;

namespace Layeron.Mew3D;

/// <summary>
/// Accumulates planar triangle data into an immutable <see cref="Mesh"/>. Use this for procedural
/// geometry; large imported models normally build their streams directly. A mesh whose vertices are
/// all white omits the color stream, so coloring it through an instance tint costs nothing per vertex.
/// </summary>
public sealed class MeshBuilder
{
    private readonly List<float> _positions = new();
    private readonly List<float> _normals = new();
    private readonly List<float> _colors = new();
    private readonly List<int> _indices = new();
    private bool _hasNonWhiteColor;

    /// <summary>Gets the number of vertices added so far.</summary>
    public int VertexCount => _positions.Count / 3;

    /// <summary>Reserves capacity for a large mesh so the lists do not repeatedly grow while building.</summary>
    public void EnsureCapacity(int vertexCount, int indexCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(vertexCount);
        ArgumentOutOfRangeException.ThrowIfNegative(indexCount);

        if (vertexCount > Array.MaxLength / 3)
        {
            throw new ArgumentOutOfRangeException(nameof(vertexCount));
        }

        _positions.EnsureCapacity(vertexCount * 3);
        _normals.EnsureCapacity(vertexCount * 3);
        _colors.EnsureCapacity(vertexCount * 3);
        _indices.EnsureCapacity(indexCount);
    }

    /// <summary>Adds one vertex and returns its index.</summary>
    public int AddVertex(Vector3 position, Vector3 normal, Vector3 color)
    {
        if (_positions.Count > Array.MaxLength - 3)
        {
            throw new InvalidOperationException("The mesh has reached the maximum vertex count.");
        }

        _positions.Add(position.X);
        _positions.Add(position.Y);
        _positions.Add(position.Z);
        _normals.Add(normal.X);
        _normals.Add(normal.Y);
        _normals.Add(normal.Z);
        _colors.Add(color.X);
        _colors.Add(color.Y);
        _colors.Add(color.Z);
        _hasNonWhiteColor |= color != Vector3.One;
        return VertexCount - 1;
    }

    /// <summary>Adds a triangle from three existing vertex indices.</summary>
    public void AddTriangle(int a, int b, int c)
    {
        _indices.Add(Checked(a));
        _indices.Add(Checked(b));
        _indices.Add(Checked(c));
    }

    /// <summary>Adds a quad as two triangles (a, b, c) and (a, c, d).</summary>
    public void AddQuad(int a, int b, int c, int d)
    {
        AddTriangle(a, b, c);
        AddTriangle(a, c, d);
    }

    /// <summary>Adds a triangle with independent vertices.</summary>
    public void AddTriangle(
        Vector3 p0, Vector3 p1, Vector3 p2,
        Vector3 n0, Vector3 n1, Vector3 n2,
        Vector3 color0, Vector3 color1, Vector3 color2)
    {
        int a = AddVertex(p0, n0, color0);
        int b = AddVertex(p1, n1, color1);
        int c = AddVertex(p2, n2, color2);
        AddTriangle(a, b, c);
    }

    /// <summary>Adds a quad as two triangles with independent vertices (a, b, c) and (a, c, d).</summary>
    public void AddQuad(
        Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3,
        Vector3 n0, Vector3 n1, Vector3 n2, Vector3 n3,
        Vector3 color0, Vector3 color1, Vector3 color2, Vector3 color3)
    {
        int a = AddVertex(p0, n0, color0);
        int b = AddVertex(p1, n1, color1);
        int c = AddVertex(p2, n2, color2);
        int d = AddVertex(p3, n3, color3);
        AddQuad(a, b, c, d);
    }

    /// <summary>Builds the mesh, optionally flipping triangles whose winding disagrees with their vertex normals.</summary>
    public Mesh Build(string? name = null, bool twoSided = false, bool orientOutward = false)
    {
        var positions = _positions.ToArray();
        var normals = _normals.ToArray();
        float[]? colors = _hasNonWhiteColor ? _colors.ToArray() : null;
        var indices = _indices.ToArray();

        if (orientOutward)
        {
            OrientTriangles(positions, normals, indices);
        }

        return Mesh.FromOwnedStreams(positions, normals, indices, colors, twoSided, name);
    }

    private static void OrientTriangles(float[] positions, float[] normals, int[] indices)
    {
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            int ia = indices[i];
            int ib = indices[i + 1];
            int ic = indices[i + 2];

            Vector3 a = ReadPosition(positions, ia);
            Vector3 b = ReadPosition(positions, ib);
            Vector3 c = ReadPosition(positions, ic);
            Vector3 geometricNormal = Vector3.Cross(b - a, c - a);
            Vector3 vertexNormal = ReadNormal(normals, ia) + ReadNormal(normals, ib) + ReadNormal(normals, ic);

            if (Vector3.Dot(geometricNormal, vertexNormal) < 0f)
            {
                indices[i + 1] = ic;
                indices[i + 2] = ib;
            }
        }
    }

    private static Vector3 ReadPosition(ReadOnlySpan<float> data, int index)
    {
        int offset = index * 3;
        return new Vector3(data[offset], data[offset + 1], data[offset + 2]);
    }

    private static Vector3 ReadNormal(ReadOnlySpan<float> data, int index)
    {
        int offset = index * 3;
        return new Vector3(data[offset], data[offset + 1], data[offset + 2]);
    }

    private int Checked(int index)
    {
        if ((uint)index >= (uint)VertexCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "The vertex index is outside the mesh.");
        }

        return index;
    }
}
