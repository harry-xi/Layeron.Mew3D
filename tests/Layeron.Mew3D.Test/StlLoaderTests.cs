using System.Numerics;
using System.Text;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Layeron.Mew3D;

namespace Layeron.Mew3D.Test;

[TestClass]
public sealed class StlLoaderTests
{
    [TestMethod]
    public void Ascii_LoadsTrianglesAndFacetNormals()
    {
        const string stl = """
            solid test
              facet normal 0 0 1
                outer loop
                  vertex 0 0 0
                  vertex 1 0 0
                  vertex 0 1 0
                endloop
              endfacet
              facet normal 0 0 1
                outer loop
                  vertex 1 0 0
                  vertex 1 1 0
                  vertex 0 1 0
                endloop
              endfacet
            endsolid test
            """;

        Mesh mesh = StlLoader.Load(Encoding.UTF8.GetBytes(stl), name: "quad");

        Assert.AreEqual("quad", mesh.Name);
        Assert.AreEqual(2, mesh.TriangleCount);
        Assert.AreEqual(6, mesh.VertexCount);
        Assert.AreEqual(MeshLayout.Soup, mesh.Layout);
        Assert.IsNull(mesh.Indices);
        Assert.IsFalse(mesh.HasVertexColors);
        AssertVector(new Vector3(0f, 0f, 1f), mesh.GetNormal(0), 1e-3f);
        AssertVector(new Vector3(0.5f, 0.5f, 0f), mesh.BoundsCenter, 1e-5f);
    }

    [TestMethod]
    public void Binary_LoadsEvenWhenHeaderStartsWithSolid()
    {
        byte[] stl = CreateBinaryStl(
            new Vector3(0f, 0f, 1f),
            new Vector3(-1f, -1f, 0f),
            new Vector3(1f, -1f, 0f),
            new Vector3(0f, 1f, 0f),
            header: "solid fake binary header");

        Mesh mesh = StlLoader.Load(stl, name: "triangle");

        Assert.AreEqual(1, mesh.TriangleCount);
        Assert.AreEqual(3, mesh.VertexCount);
        AssertVector(new Vector3(0f, 0f, 1f), mesh.GetNormal(0), 1e-3f);
    }

    [TestMethod]
    public void Binary_StreamMatchesBuffer()
    {
        byte[] stl = CreateBinaryStl(
            Vector3.UnitZ,
            Vector3.Zero,
            Vector3.UnitX,
            Vector3.UnitY);

        Mesh fromBuffer = StlLoader.Load(stl);
        using var memory = new MemoryStream(stl);
        Mesh fromStream = StlLoader.Load(memory);

        Assert.AreEqual(fromBuffer.TriangleCount, fromStream.TriangleCount);
        Assert.AreEqual(fromBuffer.GetPosition(2), fromStream.GetPosition(2));
        Assert.AreEqual(fromBuffer.GetNormal(0), fromStream.GetNormal(0));
    }

    [TestMethod]
    public void Binary_ForwardOnlyStreamIsBuffered()
    {
        byte[] stl = CreateBinaryStl(
            Vector3.UnitZ,
            Vector3.Zero,
            Vector3.UnitX,
            Vector3.UnitY);

        using var forwardOnly = new ForwardOnlyStream(stl);
        Mesh mesh = StlLoader.Load(forwardOnly);

        Assert.AreEqual(1, mesh.TriangleCount);
        Assert.AreEqual(3, mesh.VertexCount);
    }

    [TestMethod]
    public void SmoothNormals_WeldsSharedPositionsAndRecomputesNormals()
    {
        const string stl = """
            solid quad
              facet normal 0 0 1
                outer loop
                  vertex 0 0 0
                  vertex 1 0 0
                  vertex 1 1 0
                endloop
              endfacet
              facet normal 0 0 1
                outer loop
                  vertex 0 0 0
                  vertex 1 1 0
                  vertex 0 1 0
                endloop
              endfacet
            endsolid quad
            """;

        Mesh mesh = StlLoader.Load(Encoding.UTF8.GetBytes(stl), new StlLoadOptions { SmoothNormals = true });

        Assert.AreEqual(2, mesh.TriangleCount);
        Assert.AreEqual(4, mesh.VertexCount);
        Assert.AreEqual(MeshLayout.Indexed, mesh.Layout);
        for (int i = 0; i < mesh.VertexCount; i++)
        {
            AssertVector(new Vector3(0f, 0f, 1f), mesh.GetNormal(i), 1e-3f);
        }
    }

    [TestMethod]
    public void WeldVertices_MergesEqualPositionAndNormalPairs()
    {
        const string stl = """
            solid quad
              facet normal 0 0 1
                outer loop
                  vertex 0 0 0
                  vertex 1 0 0
                  vertex 1 1 0
                endloop
              endfacet
              facet normal 0 0 1
                outer loop
                  vertex 0 0 0
                  vertex 1 1 0
                  vertex 0 1 0
                endloop
              endfacet
            endsolid quad
            """;

        Mesh soup = StlLoader.Load(Encoding.UTF8.GetBytes(stl));
        Mesh welded = StlLoader.Load(Encoding.UTF8.GetBytes(stl), new StlLoadOptions { WeldVertices = true });

        Assert.AreEqual(6, soup.VertexCount);
        Assert.AreEqual(4, welded.VertexCount);
        Assert.AreEqual(MeshLayout.Soup, soup.Layout);
        Assert.AreEqual(MeshLayout.Indexed, welded.Layout);
    }

    [TestMethod]
    public void QuantizedImport_UsesCompactStreams()
    {
        const string stl = """
            solid triangle
              facet normal 0 0 1
                outer loop
                  vertex 0 0 0
                  vertex 2 0 0
                  vertex 0 4 0
                endloop
              endfacet
            endsolid triangle
            """;

        Mesh mesh = StlLoader.Load(Encoding.UTF8.GetBytes(stl), new StlLoadOptions
        {
            PositionFormat = MeshPositionFormat.Int16,
            NormalFormat = MeshNormalFormat.Oct16,
        });

        Assert.AreEqual(MeshPositionFormat.Int16, mesh.PositionFormat);
        Assert.AreEqual(MeshNormalFormat.Oct16, mesh.NormalFormat);
        AssertVector(new Vector3(2f, 0f, 0f), mesh.GetPosition(1), 1e-3f);
        AssertVector(new Vector3(0f, 4f, 0f), mesh.GetPosition(2), 1e-3f);
        AssertVector(Vector3.UnitZ, mesh.GetNormal(0), 1e-3f);
    }

    [TestMethod]
    public void TruncatedBinary_Throws()
    {
        byte[] stl = CreateBinaryStl(
            Vector3.UnitZ,
            Vector3.Zero,
            Vector3.UnitX,
            Vector3.UnitY);
        Array.Resize(ref stl, stl.Length - 1);

        Assert.ThrowsExactly<InvalidDataException>(() => StlLoader.Load(stl));
    }

    [TestMethod]
    public void Stream_ExceedingConfiguredLimit_IsRejected()
    {
        const string stl = """
            solid test
              facet normal 0 0 1
                outer loop
                  vertex 0 0 0
                  vertex 1 0 0
                  vertex 0 1 0
                endloop
              endfacet
            endsolid test
            """;
        byte[] data = Encoding.UTF8.GetBytes(stl);
        var options = new StlLoadOptions { MaxInputBytes = 32 };

        using var seekable = new MemoryStream(data);
        Assert.ThrowsExactly<InvalidDataException>(() => StlLoader.Load(seekable, options));

        using var forwardOnly = new ForwardOnlyStream(data);
        Assert.ThrowsExactly<InvalidDataException>(() => StlLoader.Load(forwardOnly, options));
    }

    [TestMethod]
    public void DefaultOptions_UseOneGiBInputLimit()
    {
        Assert.AreEqual(StlLoader.DefaultMaxInputBytes, new StlLoadOptions().MaxInputBytes);
        Assert.AreEqual(1024L * 1024 * 1024, new StlLoadOptions().MaxInputBytes);
    }

    [TestMethod]
    public void Ascii_InvalidFacetNormal_ThrowsWithLineNumber()
    {
        const string stl = """
            solid broken
              facet normal 0 0 nope
                outer loop
                  vertex 0 0 0
                  vertex 1 0 0
                  vertex 0 1 0
                endloop
              endfacet
            endsolid broken
            """;

        InvalidDataException ex = Assert.ThrowsExactly<InvalidDataException>(
            () => StlLoader.Load(Encoding.UTF8.GetBytes(stl)));
        StringAssert.Contains(ex.Message, "facet normal");
        StringAssert.Contains(ex.Message, "line 2");
    }

    [TestMethod]
    public void Ascii_MissingFacetNormalComponent_Throws()
    {
        const string stl = """
            solid broken
              facet normal 0 0
                outer loop
                  vertex 0 0 0
                  vertex 1 0 0
                  vertex 0 1 0
                endloop
              endfacet
            endsolid broken
            """;

        Assert.ThrowsExactly<InvalidDataException>(() => StlLoader.Load(Encoding.UTF8.GetBytes(stl)));
    }

    private static byte[] CreateBinaryStl(Vector3 normal, Vector3 p0, Vector3 p1, Vector3 p2, string? header = null)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);

        byte[] headerBytes = new byte[80];
        if (header is not null)
        {
            Encoding.ASCII.GetBytes(header).CopyTo(headerBytes, 0);
        }

        writer.Write(headerBytes);
        writer.Write(1u);
        WriteVector(writer, normal);
        WriteVector(writer, p0);
        WriteVector(writer, p1);
        WriteVector(writer, p2);
        writer.Write((ushort)0);
        writer.Flush();

        return stream.ToArray();
    }

    private static void WriteVector(BinaryWriter writer, Vector3 value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
        writer.Write(value.Z);
    }

    private static void AssertVector(Vector3 expected, Vector3 actual, float tolerance)
    {
        Assert.AreEqual(expected.X, actual.X, tolerance);
        Assert.AreEqual(expected.Y, actual.Y, tolerance);
        Assert.AreEqual(expected.Z, actual.Z, tolerance);
    }

    /// <summary>A stream that only supports forward reads, like a network or decompression stream.</summary>
    private sealed class ForwardOnlyStream(byte[] data) : Stream
    {
        private readonly MemoryStream _inner = new(data);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => _inner.Read(buffer);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
