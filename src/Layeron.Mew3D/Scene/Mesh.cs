using System.Numerics;

namespace Layeron.Mew3D;

/// <summary>How a mesh addresses its vertices when it is drawn.</summary>
public enum MeshLayout
{
    /// <summary>Vertices are shared through a 32-bit index stream.</summary>
    Indexed,

    /// <summary>Every triangle owns three vertices; the mesh has no index stream.</summary>
    Soup,
}

/// <summary>Storage format for the position stream.</summary>
public enum MeshPositionFormat
{
    /// <summary>Three 32-bit floats per vertex. Lossless and the default for authored geometry.</summary>
    Float32,

    /// <summary>Three signed 16-bit values per vertex plus a scale and bias per axis.</summary>
    Int16,
}

/// <summary>Storage format for the normal stream.</summary>
public enum MeshNormalFormat
{
    /// <summary>Three 32-bit floats per vertex.</summary>
    Float32,

    /// <summary>Two unsigned 16-bit octahedral coordinates per vertex.</summary>
    Oct16,
}

/// <summary>
/// An immutable triangle mesh stored as separate (planar) vertex streams. Positions, normals and the
/// optional per-vertex colors are contiguous arrays rather than an interleaved buffer, and the index
/// stream is optional: a soup mesh has one independent vertex per triangle corner.
/// <para>
/// Positions can be 32-bit floats or quantized signed 16-bit values with a per-axis scale and bias;
/// normals can be 32-bit floats or two 16-bit octahedral coordinates. Colors are sRGB and optional;
/// an instance tint is the cheaper way to color a model, so large imports normally omit them.
/// </para>
/// <para>
/// The arrays are owned by the mesh. Use <see cref="FromOwnedStreams(float[], float[], int[], float[], bool, string)"/>
/// to hand over arrays without a copy, and <see cref="ReleaseCpuData"/> once the GPU has uploaded
/// them to drop the CPU copy. Counts and bounds stay available after the release.
/// </para>
/// </summary>
public sealed class Mesh
{
    private const int InterleavedFloatsPerVertex = 9;

    private float[]? _positions;
    private short[]? _positions16;
    private float[]? _normals;
    private ushort[]? _normalsOct;
    private float[]? _colors;
    private int[]? _indices;

    private Mesh(
        float[]? positions,
        short[]? positions16,
        Vector3 positionScale,
        Vector3 positionBias,
        float[]? normals,
        ushort[]? normalsOct,
        float[]? colors,
        int[]? indices,
        bool twoSided,
        string? name)
    {
        if ((positions is null) == (positions16 is null))
        {
            throw new ArgumentException("A mesh needs exactly one position stream.");
        }

        if ((normals is null) == (normalsOct is null))
        {
            throw new ArgumentException("A mesh needs exactly one normal stream.");
        }

        int positionCount = positions?.Length ?? positions16!.Length;
        if (positionCount % 3 != 0)
        {
            throw new ArgumentException("The position stream must contain three components per vertex.");
        }

        int vertexCount = positionCount / 3;
        if (normals is not null && normals.Length != vertexCount * 3)
        {
            throw new ArgumentException("The normal stream must contain three floats per vertex.");
        }

        if (normalsOct is not null && normalsOct.Length != vertexCount * 2)
        {
            throw new ArgumentException("The octahedral normal stream must contain two values per vertex.");
        }

        if (colors is not null && colors.Length != vertexCount * 3)
        {
            throw new ArgumentException("The color stream must contain three floats per vertex.");
        }

        if (indices is not null)
        {
            if (indices.Length % 3 != 0)
            {
                throw new ArgumentException("The index stream must contain three indices per triangle.");
            }

            for (int i = 0; i < indices.Length; i++)
            {
                if ((uint)indices[i] >= (uint)vertexCount)
                {
                    throw new ArgumentException($"Index {indices[i]} at position {i} is outside the vertex range.", nameof(indices));
                }
            }
        }
        else if (vertexCount % 3 != 0)
        {
            throw new ArgumentException("A soup mesh must contain three vertices per triangle.");
        }

        if (!IsFinite(positionScale) || !IsFinite(positionBias))
        {
            throw new ArgumentException("The position scale and bias must be finite.");
        }

        _positions = positions;
        _positions16 = positions16;
        _normals = normals;
        _normalsOct = normalsOct;
        _colors = colors;
        _indices = indices;

        PositionScale = positionScale;
        PositionBias = positionBias;
        TwoSided = twoSided;
        Name = name;
        Layout = indices is null ? MeshLayout.Soup : MeshLayout.Indexed;
        PositionFormat = positions16 is null ? MeshPositionFormat.Float32 : MeshPositionFormat.Int16;
        NormalFormat = normalsOct is null ? MeshNormalFormat.Float32 : MeshNormalFormat.Oct16;
        HasVertexColors = colors is not null;
        VertexCount = vertexCount;
        IndexCount = indices?.Length ?? 0;
        TriangleCount = indices is null ? vertexCount / 3 : indices.Length / 3;

        if (vertexCount > 0)
        {
            Vector3 min = new(float.MaxValue);
            Vector3 max = new(float.MinValue);
            for (int i = 0; i < vertexCount; i++)
            {
                Vector3 point = GetPosition(i);
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }

            BoundsMin = min;
            BoundsMax = max;
            BoundsCenter = (min + max) * 0.5f;
            BoundsRadius = Vector3.Distance(max, min) * 0.5f;
        }
    }

    /// <summary>Gets the mesh name, used only for diagnostics.</summary>
    public string? Name { get; }

    /// <summary>Gets whether the back faces are also drawn.</summary>
    public bool TwoSided { get; }

    /// <summary>Gets whether vertices are shared through an index stream.</summary>
    public MeshLayout Layout { get; }

    /// <summary>Gets the storage format of the position stream.</summary>
    public MeshPositionFormat PositionFormat { get; }

    /// <summary>Gets the storage format of the normal stream.</summary>
    public MeshNormalFormat NormalFormat { get; }

    /// <summary>Gets whether the mesh carries a per-vertex color stream.</summary>
    public bool HasVertexColors { get; }

    /// <summary>Gets the number of vertices (three per triangle for a soup).</summary>
    public int VertexCount { get; }

    /// <summary>Gets the number of triangles.</summary>
    public int TriangleCount { get; }

    /// <summary>Gets the number of indices, or zero for a soup.</summary>
    public int IndexCount { get; }

    /// <summary>
    /// Gets the raw 32-bit index stream, or null for a soup mesh. Reading this after
    /// <see cref="ReleaseCpuData"/> throws for an indexed mesh; counts and <see cref="Layout"/> stay valid.
    /// </summary>
    public int[]? Indices
    {
        get
        {
            if (_indices is null && Layout == MeshLayout.Indexed && CpuDataReleased)
            {
                throw new InvalidOperationException("The mesh CPU data has been released.");
            }

            return _indices;
        }
    }

    /// <summary>Gets the per-axis scale used to decode <see cref="MeshPositionFormat.Int16"/> positions.</summary>
    public Vector3 PositionScale { get; }

    /// <summary>Gets the per-axis bias used to decode <see cref="MeshPositionFormat.Int16"/> positions.</summary>
    public Vector3 PositionBias { get; }

    /// <summary>Gets the object-space minimum corner.</summary>
    public Vector3 BoundsMin { get; }

    /// <summary>Gets the object-space maximum corner.</summary>
    public Vector3 BoundsMax { get; }

    /// <summary>Gets the object-space bounding-sphere center.</summary>
    public Vector3 BoundsCenter { get; }

    /// <summary>Gets the object-space bounding-sphere radius.</summary>
    public float BoundsRadius { get; }

    /// <summary>Gets whether the CPU-side vertex and index arrays have been released.</summary>
    public bool CpuDataReleased => _positions is null && _positions16 is null;

    /// <summary>
    /// Gets or sets whether the renderer should release the CPU arrays after the first GPU upload.
    /// The default is false; enable it for large resident meshes when reloading from storage is cheap.
    /// Only enable it when the mesh will not need a second upload in another view or context.
    /// </summary>
    public bool ReleaseCpuDataAfterUpload { get; set; }

    /// <summary>Reads one position, decoding a quantized stream when necessary.</summary>
    public Vector3 GetPosition(int vertex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(vertex);
        if (vertex >= VertexCount)
        {
            throw new ArgumentOutOfRangeException(nameof(vertex));
        }

        if (_positions is not null)
        {
            int offset = vertex * 3;
            return new Vector3(_positions[offset], _positions[offset + 1], _positions[offset + 2]);
        }

        if (_positions16 is not null)
        {
            int offset = vertex * 3;
            return new Vector3(
                MeshEncoding.DecodePosition(_positions16[offset], PositionScale.X, PositionBias.X),
                MeshEncoding.DecodePosition(_positions16[offset + 1], PositionScale.Y, PositionBias.Y),
                MeshEncoding.DecodePosition(_positions16[offset + 2], PositionScale.Z, PositionBias.Z));
        }

        throw new InvalidOperationException("The mesh CPU data has been released.");
    }

    /// <summary>Reads one normal, decoding an octahedral stream when necessary.</summary>
    public Vector3 GetNormal(int vertex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(vertex);
        if (vertex >= VertexCount)
        {
            throw new ArgumentOutOfRangeException(nameof(vertex));
        }

        if (_normals is not null)
        {
            int offset = vertex * 3;
            return new Vector3(_normals[offset], _normals[offset + 1], _normals[offset + 2]);
        }

        if (_normalsOct is not null)
        {
            int offset = vertex * 2;
            return MeshEncoding.DecodeOctahedralNormal(_normalsOct[offset], _normalsOct[offset + 1]);
        }

        throw new InvalidOperationException("The mesh CPU data has been released.");
    }

    /// <summary>Reads one vertex color; returns white when the mesh has no color stream.</summary>
    public Vector3 GetColor(int vertex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(vertex);
        if (vertex >= VertexCount)
        {
            throw new ArgumentOutOfRangeException(nameof(vertex));
        }

        if (_colors is null)
        {
            if (!HasVertexColors)
            {
                return Vector3.One;
            }

            throw new InvalidOperationException("The mesh CPU data has been released.");
        }

        int offset = vertex * 3;
        return new Vector3(_colors[offset], _colors[offset + 1], _colors[offset + 2]);
    }

    /// <summary>Reads one index from an indexed mesh.</summary>
    public int GetIndex(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        if (_indices is null)
        {
            throw CpuDataReleased
                ? new InvalidOperationException("The mesh CPU data has been released.")
                : new InvalidOperationException("The mesh is a soup and has no index stream.");
        }

        if (index >= _indices.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return _indices[index];
    }

    /// <summary>
    /// Drops the CPU-side arrays after the renderer has uploaded them. Counts, bounds and formats
    /// remain valid; reading vertices, normals or indices then throws. A mesh without a color stream
    /// still reports white.
    /// </summary>
    public void ReleaseCpuData()
    {
        _positions = null;
        _positions16 = null;
        _normals = null;
        _normalsOct = null;
        _colors = null;
        _indices = null;
        ReleaseCpuDataAfterUpload = false;
    }

    /// <summary>
    /// Creates a mesh from the classic interleaved <c>position + normal + color</c> layout (nine
    /// floats per vertex). The arrays are copied and converted into planar streams; an all-white
    /// color stream is omitted. When <paramref name="indexData"/> is null the mesh is a soup and the
    /// vertex count must be a multiple of three.
    /// </summary>
    public static Mesh Create(
        float[] vertexData,
        int[]? indexData = null,
        bool twoSided = false,
        string? name = null)
    {
        ArgumentNullException.ThrowIfNull(vertexData);

        if (vertexData.Length % InterleavedFloatsPerVertex != 0)
        {
            throw new ArgumentException(
                $"Vertex data length must be a multiple of {InterleavedFloatsPerVertex}.", nameof(vertexData));
        }

        int vertexCount = vertexData.Length / InterleavedFloatsPerVertex;
        var positions = new float[vertexCount * 3];
        var normals = new float[vertexCount * 3];
        var colors = new float[vertexCount * 3];
        bool hasNonWhiteColor = false;

        for (int i = 0; i < vertexCount; i++)
        {
            int source = i * InterleavedFloatsPerVertex;
            int target = i * 3;
            positions[target] = vertexData[source];
            positions[target + 1] = vertexData[source + 1];
            positions[target + 2] = vertexData[source + 2];
            normals[target] = vertexData[source + 3];
            normals[target + 1] = vertexData[source + 4];
            normals[target + 2] = vertexData[source + 5];
            colors[target] = vertexData[source + 6];
            colors[target + 1] = vertexData[source + 7];
            colors[target + 2] = vertexData[source + 8];
            hasNonWhiteColor |=
                colors[target] != 1f || colors[target + 1] != 1f || colors[target + 2] != 1f;
        }

        int[]? indices = indexData is null ? null : (int[])indexData.Clone();
        return new Mesh(
            positions, null, Vector3.One, Vector3.Zero, normals, null,
            hasNonWhiteColor ? colors : null, indices, twoSided, name);
    }

    /// <summary>Creates a mesh from planar position, normal, optional color and optional index arrays.</summary>
    public static Mesh CreatePlanar(
        float[] positions,
        float[] normals,
        int[]? indices = null,
        float[]? colors = null,
        bool twoSided = false,
        string? name = null)
    {
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(normals);

        return new Mesh(
            (float[])positions.Clone(),
            null,
            Vector3.One,
            Vector3.Zero,
            (float[])normals.Clone(),
            null,
            colors is null ? null : (float[])colors.Clone(),
            indices is null ? null : (int[])indices.Clone(),
            twoSided,
            name);
    }

    /// <summary>
    /// Creates a mesh from quantized positions and octahedral normals. The arrays are copied; use
    /// <see cref="FromOwnedStreams(short[], Vector3, Vector3, ushort[], int[], float[], bool, string)"/>
    /// to hand over ownership instead.
    /// </summary>
    public static Mesh CreateQuantized(
        short[] positions,
        Vector3 positionScale,
        Vector3 positionBias,
        ushort[] octahedralNormals,
        int[]? indices = null,
        float[]? colors = null,
        bool twoSided = false,
        string? name = null)
    {
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(octahedralNormals);

        return new Mesh(
            null,
            (short[])positions.Clone(),
            positionScale,
            positionBias,
            null,
            (ushort[])octahedralNormals.Clone(),
            colors is null ? null : (float[])colors.Clone(),
            indices is null ? null : (int[])indices.Clone(),
            twoSided,
            name);
    }

    /// <summary>
    /// Takes ownership of the planar arrays. The caller must not mutate or reuse them afterwards.
    /// Pass null for <paramref name="indices"/> to create a soup mesh.
    /// </summary>
    public static Mesh FromOwnedStreams(
        float[] positions,
        float[] normals,
        int[]? indices = null,
        float[]? colors = null,
        bool twoSided = false,
        string? name = null)
    {
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(normals);

        return new Mesh(positions, null, Vector3.One, Vector3.Zero, normals, null, colors, indices, twoSided, name);
    }

    /// <summary>Takes ownership of float positions and octahedral normal arrays.</summary>
    public static Mesh FromOwnedStreams(
        float[] positions,
        ushort[] octahedralNormals,
        int[]? indices = null,
        float[]? colors = null,
        bool twoSided = false,
        string? name = null)
    {
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(octahedralNormals);

        return new Mesh(positions, null, Vector3.One, Vector3.Zero, null, octahedralNormals, colors, indices, twoSided, name);
    }

    /// <summary>Takes ownership of quantized positions and float normal arrays.</summary>
    public static Mesh FromOwnedStreams(
        short[] positions,
        Vector3 positionScale,
        Vector3 positionBias,
        float[] normals,
        int[]? indices = null,
        float[]? colors = null,
        bool twoSided = false,
        string? name = null)
    {
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(normals);

        return new Mesh(null, positions, positionScale, positionBias, normals, null, colors, indices, twoSided, name);
    }

    /// <summary>Takes ownership of quantized positions and octahedral normal arrays.</summary>
    public static Mesh FromOwnedStreams(
        short[] positions,
        Vector3 positionScale,
        Vector3 positionBias,
        ushort[] octahedralNormals,
        int[]? indices = null,
        float[]? colors = null,
        bool twoSided = false,
        string? name = null)
    {
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(octahedralNormals);

        return new Mesh(null, positions, positionScale, positionBias, null, octahedralNormals, colors, indices, twoSided, name);
    }

    internal float[]? PositionFloatArray => _positions;
    internal short[]? PositionInt16Array => _positions16;
    internal float[]? NormalFloatArray => _normals;
    internal ushort[]? NormalOct16Array => _normalsOct;
    internal float[]? ColorFloatArray => _colors;
    internal int[]? IndexArray => _indices;

    private static bool IsFinite(Vector3 value)
        => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
