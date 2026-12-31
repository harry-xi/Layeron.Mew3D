using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace Layeron.Mew3D;

/// <summary>Options used when importing an STL model.</summary>
public sealed class StlLoadOptions
{
    /// <summary>
    /// Gets or sets the sRGB color written to every vertex. STL carries no color information, so a
    /// single color (or a per-instance tint) is the natural fit for Mew3D's untextured pipeline.
    /// White, the default, omits the per-vertex color stream entirely.
    /// </summary>
    public Vector3 Color { get; set; } = Vector3.One;

    /// <summary>
    /// Gets or sets whether vertices at the same position are welded and their facet normals
    /// averaged. This produces smooth shading and a much smaller mesh for curved surfaces. The
    /// default is false, which preserves the STL's per-facet normals.
    /// </summary>
    public bool SmoothNormals { get; set; }

    /// <summary>
    /// Gets or sets whether facet normals are recomputed from triangle winding instead of trusting
    /// the values in the file. The default is false. When <see cref="SmoothNormals"/> is true,
    /// area-weighted geometric normals are always used.
    /// </summary>
    public bool RecalculateNormals { get; set; }

    /// <summary>
    /// Gets or sets whether vertices with identical position and normal are merged when
    /// <see cref="SmoothNormals"/> is false. This reduces the vertex buffer for meshes that contain
    /// repeated facets, at the cost of a temporary hash table. The default is false so importing a
    /// million-triangle model stays a single linear pass with predictable memory use.
    /// </summary>
    public bool WeldVertices { get; set; }

    /// <summary>Gets or sets whether back faces are drawn. Use this for open or inconsistently wound models.</summary>
    public bool TwoSided { get; set; }

    /// <summary>
    /// Gets or sets the position storage format. The default, <see cref="MeshPositionFormat.Float32"/>,
    /// preserves the file's precision; <see cref="MeshPositionFormat.Int16"/> is a compact,
    /// near-lossless choice for models that already live on a regular grid.
    /// </summary>
    public MeshPositionFormat PositionFormat { get; set; } = MeshPositionFormat.Float32;

    /// <summary>
    /// Gets or sets the normal storage format. The default, <see cref="MeshNormalFormat.Oct16"/>,
    /// keeps normals visually identical while using one third of the float stream's memory.
    /// </summary>
    /// <summary>
    /// Gets or sets the maximum number of bytes accepted from a stream. The default is 1 GiB
    /// (<see cref="StlLoader.DefaultMaxInputBytes"/>). Streams larger than this are rejected before
    /// being materialized or decoded, keeping malformed or huge inputs from exhausting memory.
    /// </summary>
    public long MaxInputBytes { get; set; } = StlLoader.DefaultMaxInputBytes;

    public MeshNormalFormat NormalFormat { get; set; } = MeshNormalFormat.Oct16;
}

/// <summary>
/// Imports binary and ASCII STL files into a <see cref="Mesh"/>. STL is a triangle soup with no
/// texture coordinates; the loader keeps that layout and omits an index stream unless welding is
/// requested. Binary streams are parsed in batches instead of being copied into memory first.
/// </summary>
public static class StlLoader
{
    /// <summary>Default maximum number of input bytes accepted by the stream overload of <see cref="Load(Stream, StlLoadOptions?, string?)"/>.</summary>
    public const long DefaultMaxInputBytes = 1L << 30;

    private const int BinaryHeaderSize = 80;
    private const int BinaryTriangleSize = 50;
    private const int BinaryDataOffset = BinaryHeaderSize + sizeof(uint);
    private const int BinaryBatchTriangles = 1024;

    /// <summary>Loads an STL file from disk.</summary>
    public static Mesh Load(string path, StlLoadOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        // Stream the file instead of materializing the whole STL as a byte[]; the sinks already
        // allocate their exact output size.
        using var stream = File.OpenRead(path);
        return Load(stream, options, Path.GetFileNameWithoutExtension(path));
    }

    /// <summary>Loads an STL model from an in-memory buffer.</summary>
    public static Mesh Load(ReadOnlySpan<byte> data, StlLoadOptions? options = null, string? name = null)
    {
        options ??= new StlLoadOptions();

        if (data.Length == 0)
        {
            throw new InvalidDataException("The STL data is empty.");
        }

        return IsBinary(data)
            ? LoadBinary(data, options, name)
            : LoadAscii(data, options, name);
    }

    /// <summary>
    /// Reads an STL model from a stream. The stream is not disposed. Seekable streams are parsed in
    /// place; a forward-only stream is copied to a temporary buffer first.
    /// </summary>
    public static Mesh Load(Stream stream, StlLoadOptions? options = null, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= new StlLoadOptions();

        if (options.MaxInputBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxInputBytes must be positive.");
        }

        // Spans and strings are int-indexed, so never accept more than can be represented in memory.
        long maxInputBytes = Math.Min(options.MaxInputBytes, int.MaxValue);

        if (!stream.CanSeek)
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[64 * 1024];
            long total = 0;
            while (true)
            {
                int read = stream.Read(chunk, 0, chunk.Length);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (total > maxInputBytes)
                {
                    throw new InvalidDataException(
                        $"The STL stream exceeds the maximum supported input size of {maxInputBytes} bytes.");
                }

                buffer.Write(chunk, 0, read);
            }

            return Load(buffer.GetBuffer().AsSpan(0, (int)total), options, name);
        }

        long origin = stream.Position;
        long remaining = stream.Length - origin;
        if (remaining <= 0)
        {
            throw new InvalidDataException("The STL data is empty.");
        }

        if (remaining > maxInputBytes)
        {
            throw new InvalidDataException(
                $"The STL stream is {remaining} bytes, exceeding the maximum supported input size of {maxInputBytes} bytes.");
        }

        Span<byte> header = stackalloc byte[BinaryDataOffset];
        int headerLength = ReadAtMost(stream, header);
        stream.Position = origin;

        if (headerLength >= BinaryDataOffset)
        {
            uint declared = BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(BinaryHeaderSize, sizeof(uint)));
            if (declared > int.MaxValue / 3)
            {
                throw new InvalidDataException("The binary STL triangle count is too large.");
            }

            long expectedLength = BinaryDataOffset + (long)declared * BinaryTriangleSize;
            bool binary = expectedLength == remaining || !StartsWithSolid(header[..headerLength]);
            if (binary)
            {
                if (expectedLength > remaining)
                {
                    throw new InvalidDataException(
                        $"The binary STL declares {declared} triangles but only {remaining} bytes are available.");
                }

                stream.Position = origin + BinaryDataOffset;
                return LoadBinaryStream(stream, (int)declared, options, name);
            }
        }
        else if (!StartsWithSolid(header[..headerLength]))
        {
            throw new InvalidDataException("The binary STL header is truncated.");
        }

        stream.Position = origin;
        using var reader = new StreamReader(
            stream,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: true,
            bufferSize: 64 * 1024,
            leaveOpen: true);
        return LoadAscii(reader.ReadToEnd().AsSpan(), options, name);
    }

    private static int ReadAtMost(Stream stream, Span<byte> buffer)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = stream.Read(buffer[total..]);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static bool IsBinary(ReadOnlySpan<byte> data)
    {
        if (data.Length >= BinaryDataOffset)
        {
            uint triangleCount = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(BinaryHeaderSize, sizeof(uint)));
            long expectedLength = BinaryDataOffset + (long)triangleCount * BinaryTriangleSize;
            if (expectedLength == data.Length)
            {
                return true;
            }

            // Some binary exporters put a "solid ..." sentinel in the 80-byte header. Prefer an
            // exact length match above; otherwise the ASCII marker wins. Anything else with a
            // binary-sized header is treated as binary so truncated files fail with a binary error.
            return !StartsWithSolid(data);
        }

        return false;
    }

    private static bool StartsWithSolid(ReadOnlySpan<byte> data)
    {
        int index = 0;
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
        {
            index = 3;
        }

        while (index < data.Length &&
            (data[index] == (byte)' ' || data[index] == (byte)'\t' ||
             data[index] == (byte)'\r' || data[index] == (byte)'\n'))
        {
            index++;
        }

        ReadOnlySpan<byte> token = "solid"u8;
        return data.Length - index >= token.Length &&
            data.Slice(index, token.Length).SequenceEqual(token);
    }

    private static Mesh LoadBinary(ReadOnlySpan<byte> data, StlLoadOptions options, string? name)
    {
        if (data.Length < BinaryDataOffset)
        {
            throw new InvalidDataException("The binary STL header is truncated.");
        }

        uint rawCount = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(BinaryHeaderSize, sizeof(uint)));
        if (rawCount > int.MaxValue)
        {
            throw new InvalidDataException("The binary STL triangle count is too large.");
        }

        int triangleCount = (int)rawCount;
        long requiredLength = BinaryDataOffset + (long)triangleCount * BinaryTriangleSize;
        if (requiredLength > data.Length)
        {
            throw new InvalidDataException(
                $"The binary STL declares {triangleCount} triangles but only {data.Length} bytes are available.");
        }

        TriangleSink sink = CreateSink(triangleCount, options);
        for (int i = 0; i < triangleCount; i++)
        {
            ReadOnlySpan<byte> record = data.Slice(BinaryDataOffset + i * BinaryTriangleSize, BinaryTriangleSize);
            ReadBinaryRecord(record, sink);
        }

        return sink.Build(options, name);
    }

    private static Mesh LoadBinaryStream(Stream stream, int triangleCount, StlLoadOptions options, string? name)
    {
        TriangleSink sink = CreateSink(triangleCount, options);
        var buffer = new byte[BinaryBatchTriangles * BinaryTriangleSize];
        int remaining = triangleCount;

        while (remaining > 0)
        {
            int batch = Math.Min(remaining, BinaryBatchTriangles);
            int byteCount = batch * BinaryTriangleSize;
            stream.ReadExactly(buffer, 0, byteCount);

            for (int i = 0; i < batch; i++)
            {
                ReadBinaryRecord(buffer.AsSpan(i * BinaryTriangleSize, BinaryTriangleSize), sink);
            }

            remaining -= batch;
        }

        return sink.Build(options, name);
    }

    private static void ReadBinaryRecord(ReadOnlySpan<byte> record, TriangleSink sink)
    {
        Vector3 normal = ReadVector3(record, 0);
        Vector3 p0 = ReadVector3(record, 12);
        Vector3 p1 = ReadVector3(record, 24);
        Vector3 p2 = ReadVector3(record, 36);
        sink.Add(normal, p0, p1, p2);
    }

    private static Mesh LoadAscii(ReadOnlySpan<byte> data, StlLoadOptions options, string? name)
    {
        string text = Encoding.UTF8.GetString(data);
        return LoadAscii(text.AsSpan(), options, name);
    }

    private static Mesh LoadAscii(ReadOnlySpan<char> span, StlLoadOptions options, string? name)
    {
        if (span.Length > 0 && span[0] == '\uFEFF')
        {
            span = span.Slice(1);
        }

        int triangleCount = CountAsciiTriangles(span);
        TriangleSink sink = CreateSink(triangleCount, options);

        Vector3 facetNormal = default;
        Vector3 p0 = default;
        Vector3 p1 = default;
        Vector3 p2 = default;
        int verticesInFacet = 0;
        int lineNumber = 0;

        while (!span.IsEmpty)
        {
            int lineEnd = span.IndexOf('\n');
            ReadOnlySpan<char> line;
            if (lineEnd < 0)
            {
                line = span;
                span = default;
            }
            else
            {
                line = span.Slice(0, lineEnd);
                span = span.Slice(lineEnd + 1);
            }

            lineNumber++;
            line = line.Trim();
            if (line.IsEmpty)
            {
                continue;
            }

            if (StartsWithKeyword(line, "vertex"))
            {
                if (!TryParseVector3(line.Slice("vertex".Length), out Vector3 position))
                {
                    throw new InvalidDataException("The ASCII STL contains an invalid vertex line.");
                }

                if (verticesInFacet == 0)
                {
                    p0 = position;
                }
                else if (verticesInFacet == 1)
                {
                    p1 = position;
                }
                else
                {
                    p2 = position;
                }

                verticesInFacet++;
                if (verticesInFacet == 3)
                {
                    sink.Add(facetNormal, p0, p1, p2);
                    verticesInFacet = 0;
                    facetNormal = default;
                }
            }
            else if (StartsWithKeyword(line, "facet"))
            {
                int normalIndex = line.IndexOf("normal".AsSpan(), StringComparison.OrdinalIgnoreCase);
                if (normalIndex >= 0 &&
                    !TryParseVector3(line.Slice(normalIndex + "normal".Length), out facetNormal))
                {
                    throw new InvalidDataException(
                        $"The ASCII STL contains an invalid facet normal on line {lineNumber}: '{line.ToString()}'.");
                }
            }
        }

        if (verticesInFacet != 0)
        {
            throw new InvalidDataException("The ASCII STL ends in the middle of a facet.");
        }

        return sink.Build(options, name);
    }

    private static int CountAsciiTriangles(ReadOnlySpan<char> text)
    {
        int vertices = 0;

        while (!text.IsEmpty)
        {
            int lineEnd = text.IndexOf('\n');
            ReadOnlySpan<char> line;
            if (lineEnd < 0)
            {
                line = text;
                text = default;
            }
            else
            {
                line = text.Slice(0, lineEnd);
                text = text.Slice(lineEnd + 1);
            }

            line = line.Trim();
            if (StartsWithKeyword(line, "vertex"))
            {
                vertices++;
            }
        }

        if (vertices == 0 || vertices % 3 != 0)
        {
            throw new InvalidDataException("The ASCII STL does not contain a valid triangle list.");
        }

        return vertices / 3;
    }

    private static bool StartsWithKeyword(ReadOnlySpan<char> line, string keyword)
    {
        if (line.Length < keyword.Length ||
            !line.StartsWith(keyword.AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return line.Length == keyword.Length || char.IsWhiteSpace(line[keyword.Length]);
    }

    private static bool TryParseVector3(ReadOnlySpan<char> text, out Vector3 value)
    {
        value = default;

        Span<float> components = stackalloc float[3];
        int cursor = 0;

        for (int component = 0; component < 3; component++)
        {
            while (cursor < text.Length && char.IsWhiteSpace(text[cursor]))
            {
                cursor++;
            }

            int start = cursor;
            while (cursor < text.Length && !char.IsWhiteSpace(text[cursor]))
            {
                cursor++;
            }

            if (start == cursor ||
                !float.TryParse(text.Slice(start, cursor - start),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out components[component]))
            {
                return false;
            }
        }

        value = new Vector3(components[0], components[1], components[2]);
        return true;
    }

    private static Vector3 ReadVector3(ReadOnlySpan<byte> data, int offset)
    {
        return new Vector3(
            BinaryPrimitives.ReadSingleLittleEndian(data.Slice(offset, sizeof(float))),
            BinaryPrimitives.ReadSingleLittleEndian(data.Slice(offset + sizeof(float), sizeof(float))),
            BinaryPrimitives.ReadSingleLittleEndian(data.Slice(offset + 2 * sizeof(float), sizeof(float))));
    }

    private static TriangleSink CreateSink(int triangleCount, StlLoadOptions options)
    {
        if (triangleCount < 0)
        {
            throw new InvalidDataException("The STL triangle count is negative.");
        }

        long vertexCount = (long)triangleCount * 3;
        long floatCount = vertexCount * 3;
        long indexCount = (long)triangleCount * 3;
        if (floatCount > Array.MaxLength || indexCount > Array.MaxLength)
        {
            throw new InvalidDataException("The STL model is too large for a single mesh.");
        }

        return options.SmoothNormals
            ? new SmoothSink(triangleCount, options)
            : options.WeldVertices
                ? new WeldedSink(triangleCount, options)
                : new SoupSink(triangleCount, options);
    }

    private static Vector3 ResolveFlatNormal(Vector3 storedNormal, Vector3 p0, Vector3 p1, Vector3 p2, bool recalculateNormals)
    {
        if (!recalculateNormals && storedNormal.LengthSquared() > 1e-12f)
        {
            return Vector3.Normalize(storedNormal);
        }

        return MathUtil.NormalizeOr(Vector3.Cross(p1 - p0, p2 - p0), Vector3.UnitY);
    }

    private static bool WantsVertexColors(StlLoadOptions options)
        => options.Color != Vector3.One;

    private static void WriteVertex(
        float[] positions,
        float[] normals,
        float[]? colors,
        int vertexIndex,
        Vector3 position,
        Vector3 normal,
        Vector3 color)
    {
        int offset = vertexIndex * 3;
        positions[offset] = position.X;
        positions[offset + 1] = position.Y;
        positions[offset + 2] = position.Z;
        normals[offset] = normal.X;
        normals[offset + 1] = normal.Y;
        normals[offset + 2] = normal.Z;

        if (colors is not null)
        {
            colors[offset] = color.X;
            colors[offset + 1] = color.Y;
            colors[offset + 2] = color.Z;
        }
    }

    private static Mesh CreateMesh(
        float[] positions,
        float[] normals,
        int[]? indices,
        float[]? colors,
        StlLoadOptions options,
        string? name)
    {
        bool quantize = options.PositionFormat == MeshPositionFormat.Int16;
        if (options.NormalFormat == MeshNormalFormat.Oct16)
        {
            ushort[] encodedNormals = MeshEncoding.EncodeOctahedralNormals(normals);
            if (quantize)
            {
                MeshEncoding.QuantizePositions(positions, out short[] quantized, out Vector3 scale, out Vector3 bias);
                return Mesh.FromOwnedStreams(
                    quantized, scale, bias, encodedNormals, indices, colors, options.TwoSided, name);
            }

            return Mesh.FromOwnedStreams(positions, encodedNormals, indices, colors, options.TwoSided, name);
        }

        if (quantize)
        {
            MeshEncoding.QuantizePositions(positions, out short[] quantized, out Vector3 scale, out Vector3 bias);
            return Mesh.FromOwnedStreams(
                quantized, scale, bias, normals, indices, colors, options.TwoSided, name);
        }

        return Mesh.FromOwnedStreams(positions, normals, indices, colors, options.TwoSided, name);
    }

    private abstract class TriangleSink
    {
        public abstract void Add(Vector3 storedNormal, Vector3 p0, Vector3 p1, Vector3 p2);

        public abstract Mesh Build(StlLoadOptions options, string? name);
    }

    /// <summary>One vertex per triangle with per-facet normals. This is the fastest and most faithful path.</summary>
    private sealed class SoupSink : TriangleSink
    {
        private readonly float[] _positions;
        private readonly float[] _normals;
        private readonly float[]? _colors;
        private readonly Vector3 _color;
        private readonly bool _recalculateNormals;
        private int _vertexCount;

        public SoupSink(int triangleCount, StlLoadOptions options)
        {
            _positions = new float[triangleCount * 9];
            _normals = new float[_positions.Length];
            _colors = WantsVertexColors(options) ? new float[_positions.Length] : null;
            _color = options.Color;
            _recalculateNormals = options.RecalculateNormals;
        }

        public override void Add(Vector3 storedNormal, Vector3 p0, Vector3 p1, Vector3 p2)
        {
            Vector3 normal = ResolveFlatNormal(storedNormal, p0, p1, p2, _recalculateNormals);

            int index = _vertexCount;
            WriteVertex(_positions, _normals, _colors, index, p0, normal, _color);
            WriteVertex(_positions, _normals, _colors, index + 1, p1, normal, _color);
            WriteVertex(_positions, _normals, _colors, index + 2, p2, normal, _color);
            _vertexCount += 3;
        }

        public override Mesh Build(StlLoadOptions options, string? name)
            => CreateMesh(_positions, _normals, null, _colors, options, name);
    }

    /// <summary>Welds vertices that share both position and normal.</summary>
    private sealed class WeldedSink : TriangleSink
    {
        private readonly record struct VertexKey(Vector3 Position, Vector3 Normal);

        private readonly Dictionary<VertexKey, int> _lookup;
        private float[] _positions;
        private float[] _normals;
        private float[]? _colors;
        private readonly int[] _indices;
        private readonly Vector3 _color;
        private readonly bool _recalculateNormals;
        private int _vertexCount;
        private int _indexCount;

        public WeldedSink(int triangleCount, StlLoadOptions options)
        {
            int capacity = triangleCount * 9;
            _positions = new float[capacity];
            _normals = new float[capacity];
            _colors = WantsVertexColors(options) ? new float[capacity] : null;
            _indices = new int[triangleCount * 3];
            _lookup = new Dictionary<VertexKey, int>(Math.Min(Math.Max(triangleCount, 16), 1_000_000));
            _color = options.Color;
            _recalculateNormals = options.RecalculateNormals;
        }

        public override void Add(Vector3 storedNormal, Vector3 p0, Vector3 p1, Vector3 p2)
        {
            Vector3 normal = ResolveFlatNormal(storedNormal, p0, p1, p2, _recalculateNormals);

            _indices[_indexCount++] = GetOrAdd(p0, normal);
            _indices[_indexCount++] = GetOrAdd(p1, normal);
            _indices[_indexCount++] = GetOrAdd(p2, normal);
        }

        public override Mesh Build(StlLoadOptions options, string? name)
        {
            int vertexFloats = _vertexCount * 3;
            if (vertexFloats != _positions.Length)
            {
                Array.Resize(ref _positions, vertexFloats);
                Array.Resize(ref _normals, vertexFloats);

                if (_colors is not null)
                {
                    var colors = _colors;
                    Array.Resize(ref colors, vertexFloats);
                    _colors = colors;
                }
            }

            return CreateMesh(_positions, _normals, _indices, _colors, options, name);
        }

        private int GetOrAdd(Vector3 position, Vector3 normal)
        {
            var key = new VertexKey(position, normal);
            if (_lookup.TryGetValue(key, out int existing))
            {
                return existing;
            }

            int index = _vertexCount++;
            WriteVertex(_positions, _normals, _colors, index, position, normal, _color);
            _lookup.Add(key, index);
            return index;
        }
    }

    /// <summary>Welds by position and averages area-weighted facet normals for smooth shading.</summary>
    private sealed class SmoothSink : TriangleSink
    {
        private readonly Dictionary<Vector3, int> _lookup;
        private float[] _positions;
        private float[] _normals;
        private float[]? _colors;
        private readonly int[] _indices;
        private readonly Vector3 _color;
        private int _vertexCount;
        private int _indexCount;

        public SmoothSink(int triangleCount, StlLoadOptions options)
        {
            int capacity = triangleCount * 9;
            _positions = new float[capacity];
            _normals = new float[capacity];
            _colors = WantsVertexColors(options) ? new float[capacity] : null;
            _indices = new int[triangleCount * 3];
            _lookup = new Dictionary<Vector3, int>(Math.Min(Math.Max(triangleCount, 16), 1_000_000));
            _color = options.Color;
        }

        public override void Add(Vector3 storedNormal, Vector3 p0, Vector3 p1, Vector3 p2)
        {
            // Cross product length is proportional to triangle area, which gives a better
            // approximation of the surface normal than averaging unit facet normals.
            Vector3 faceNormal = Vector3.Cross(p1 - p0, p2 - p0);
            if (faceNormal.LengthSquared() < 1e-12f)
            {
                faceNormal = MathUtil.NormalizeOr(storedNormal, Vector3.UnitY);
            }

            int i0 = GetOrAdd(p0);
            int i1 = GetOrAdd(p1);
            int i2 = GetOrAdd(p2);

            AddNormal(i0, faceNormal);
            if (i1 != i0)
            {
                AddNormal(i1, faceNormal);
            }

            if (i2 != i0 && i2 != i1)
            {
                AddNormal(i2, faceNormal);
            }

            _indices[_indexCount++] = i0;
            _indices[_indexCount++] = i1;
            _indices[_indexCount++] = i2;
        }

        public override Mesh Build(StlLoadOptions options, string? name)
        {
            for (int i = 0; i < _vertexCount; i++)
            {
                int offset = i * 3;
                Vector3 normal = MathUtil.NormalizeOr(
                    new Vector3(_normals[offset], _normals[offset + 1], _normals[offset + 2]),
                    Vector3.UnitY);
                _normals[offset] = normal.X;
                _normals[offset + 1] = normal.Y;
                _normals[offset + 2] = normal.Z;
            }

            int vertexFloats = _vertexCount * 3;
            if (vertexFloats != _positions.Length)
            {
                Array.Resize(ref _positions, vertexFloats);
                Array.Resize(ref _normals, vertexFloats);

                if (_colors is not null)
                {
                    var colors = _colors;
                    Array.Resize(ref colors, vertexFloats);
                    _colors = colors;
                }
            }

            return CreateMesh(_positions, _normals, _indices, _colors, options, name);
        }

        private int GetOrAdd(Vector3 position)
        {
            if (_lookup.TryGetValue(position, out int existing))
            {
                return existing;
            }

            int index = _vertexCount++;
            WriteVertex(_positions, _normals, _colors, index, position, Vector3.Zero, _color);
            _lookup.Add(position, index);
            return index;
        }

        private void AddNormal(int index, Vector3 normal)
        {
            int offset = index * 3;
            _normals[offset] += normal.X;
            _normals[offset + 1] += normal.Y;
            _normals[offset + 2] += normal.Z;
        }
    }
}
