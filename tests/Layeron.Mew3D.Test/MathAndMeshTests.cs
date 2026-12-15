using System.Numerics;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Layeron.Mew3D;

namespace Layeron.Mew3D.Test;

[TestClass]
public sealed class MathAndMeshTests
{
    [TestMethod]
    public void Perspective_MapsNearAndFarToOpenGlDepthRange()
    {
        Matrix4x4 projection = MathUtil.CreatePerspectiveFov(
            MathF.PI / 3f, aspectRatio: 16f / 9f, nearPlane: 0.5f, farPlane: 80f);

        float nearDepth = TransformDepth(projection, -0.5f);
        float farDepth = TransformDepth(projection, -80f);

        Assert.AreEqual(-1f, nearDepth, 1e-4f);
        Assert.AreEqual(1f, farDepth, 1e-3f);
    }

    [TestMethod]
    public void Cube_HasTwelveOutwardFacingTriangles()
    {
        Mesh cube = MeshPrimitives.CreateCube(2f);

        Assert.AreEqual(24, cube.VertexCount);
        Assert.AreEqual(12, cube.TriangleCount);
        Assert.AreEqual(MeshLayout.Indexed, cube.Layout);

        int[] indices = cube.Indices!;
        for (int i = 0; i < indices.Length; i += 3)
        {
            int ia = indices[i];
            int ib = indices[i + 1];
            int ic = indices[i + 2];
            Vector3 a = cube.GetPosition(ia);
            Vector3 b = cube.GetPosition(ib);
            Vector3 c = cube.GetPosition(ic);
            Vector3 geometric = Vector3.Cross(b - a, c - a);
            Vector3 vertex = cube.GetNormal(ia) + cube.GetNormal(ib) + cube.GetNormal(ic);
            Assert.IsGreaterThan(0f, Vector3.Dot(geometric, vertex), $"triangle {i / 3} is inward-facing");
        }
    }

    [TestMethod]
    public void SphereAndTorus_AreClosedOutwardMeshes()
    {
        foreach (Mesh mesh in new[]
        {
            MeshPrimitives.CreateSphere(1f, 16, 8),
            MeshPrimitives.CreateTorus(1f, 0.3f, 16, 8),
            MeshPrimitives.CreateCylinder(0.5f, 1f, 12),
        })
        {
            Assert.IsGreaterThan(0, mesh.TriangleCount);
            int[] indices = mesh.Indices!;
            for (int i = 0; i < indices.Length; i += 3)
            {
                int ia = indices[i];
                int ib = indices[i + 1];
                int ic = indices[i + 2];
                Vector3 a = mesh.GetPosition(ia);
                Vector3 b = mesh.GetPosition(ib);
                Vector3 c = mesh.GetPosition(ic);
                Vector3 geometric = Vector3.Cross(b - a, c - a);
                if (geometric.LengthSquared() < 1e-10f)
                {
                    continue; // pole triangles from the UV sphere
                }

                Vector3 vertex = mesh.GetNormal(ia) + mesh.GetNormal(ib) + mesh.GetNormal(ic);
                Assert.IsGreaterThan(0f, Vector3.Dot(geometric, vertex), $"{mesh.Name} has an inward-facing triangle");
            }
        }
    }

    [TestMethod]
    public void Mesh_CanUseIndicesAboveTheSixteenBitRange()
    {
        const int vertexCount = 70_000;
        const int floatsPerVertex = 9;
        var vertices = new float[vertexCount * floatsPerVertex];
        for (int i = 0; i < vertexCount; i++)
        {
            int offset = i * floatsPerVertex;
            vertices[offset] = i;
            vertices[offset + 4] = 1f;
            vertices[offset + 6] = 1f;
            vertices[offset + 7] = 1f;
            vertices[offset + 8] = 1f;
        }

        Mesh mesh = Mesh.Create(vertices, [0, 65_000, 69_999]);

        Assert.AreEqual(vertexCount, mesh.VertexCount);
        Assert.AreEqual(1, mesh.TriangleCount);
        Assert.AreEqual(69_999, mesh.Indices![2]);
        Assert.IsFalse(mesh.HasVertexColors);
    }

    [TestMethod]
    public void PlanarMesh_StoresSeparateStreams()
    {
        var positions = new float[]
        {
            0f, 0f, 0f,
            1f, 0f, 0f,
            0f, 1f, 0f,
        };
        var normals = new float[]
        {
            0f, 0f, 1f,
            0f, 0f, 1f,
            0f, 0f, 1f,
        };

        Mesh mesh = Mesh.CreatePlanar(positions, normals, indices: null);

        Assert.AreEqual(MeshLayout.Soup, mesh.Layout);
        Assert.AreEqual(MeshPositionFormat.Float32, mesh.PositionFormat);
        Assert.AreEqual(MeshNormalFormat.Float32, mesh.NormalFormat);
        Assert.IsFalse(mesh.HasVertexColors);
        Assert.AreEqual(1, mesh.TriangleCount);
        Assert.IsNull(mesh.Indices);
        Assert.AreEqual(new Vector3(1f, 0f, 0f), mesh.GetPosition(1));
        Assert.AreEqual(Vector3.UnitZ, mesh.GetNormal(0));
        Assert.AreEqual(Vector3.One, mesh.GetColor(0));
    }

    [TestMethod]
    public void CreatePlanar_ClonesInputArrays()
    {
        var positions = new float[] { 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f };
        var normals = new float[] { 0f, 0f, 1f, 0f, 0f, 1f, 0f, 0f, 1f };

        Mesh mesh = Mesh.CreatePlanar(positions, normals);
        positions[3] = 99f;

        Assert.AreEqual(1f, mesh.GetPosition(1).X);
    }

    [TestMethod]
    public void FromOwnedStreams_TakesOwnershipWithoutCopying()
    {
        var positions = new float[] { 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f };
        var normals = new float[] { 0f, 0f, 1f, 0f, 0f, 1f, 0f, 0f, 1f };
        int[] indices = [0, 1, 2];

        Mesh mesh = Mesh.FromOwnedStreams(positions, normals, indices);

        Assert.AreSame(indices, mesh.Indices);
        Assert.AreEqual(MeshLayout.Indexed, mesh.Layout);
    }

    [TestMethod]
    public void QuantizedPositions_RoundTripWithinOneStep()
    {
        var positions = new float[]
        {
            -3.25f, 0.5f, 100f,
            12f, -8f, 101.5f,
            3f, 4f, 99f,
        };

        MeshEncoding.QuantizePositions(positions, out short[] quantized, out Vector3 scale, out Vector3 bias);
        Mesh mesh = Mesh.FromOwnedStreams(
            quantized,
            scale,
            bias,
            new ushort[] { 0, 32768, 0, 32768, 0, 32768 },
            indices: null,
            colors: null);

        for (int i = 0; i < positions.Length / 3; i++)
        {
            Vector3 expected = new(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]);
            Vector3 actual = mesh.GetPosition(i);
            Assert.AreEqual(expected.X, actual.X, scale.X + 1e-4f);
            Assert.AreEqual(expected.Y, actual.Y, scale.Y + 1e-4f);
            Assert.AreEqual(expected.Z, actual.Z, scale.Z + 1e-4f);
        }

        Assert.AreEqual(MeshPositionFormat.Int16, mesh.PositionFormat);
    }

    [TestMethod]
    public void OctahedralNormals_RoundTrip()
    {
        Vector3[] normals =
        [
            Vector3.UnitX,
            -Vector3.UnitY,
            Vector3.UnitZ,
            -Vector3.UnitZ,
            Vector3.Normalize(new Vector3(1f, 2f, 3f)),
            Vector3.Normalize(new Vector3(-0.4f, 0.2f, -0.8f)),
        ];

        var floats = new float[normals.Length * 3];
        for (int i = 0; i < normals.Length; i++)
        {
            floats[i * 3] = normals[i].X;
            floats[i * 3 + 1] = normals[i].Y;
            floats[i * 3 + 2] = normals[i].Z;
        }

        ushort[] encoded = MeshEncoding.EncodeOctahedralNormals(floats);
        for (int i = 0; i < normals.Length; i++)
        {
            Vector3 decoded = MeshEncoding.DecodeOctahedralNormal(encoded[i * 2], encoded[i * 2 + 1]);
            Assert.AreEqual(normals[i].X, decoded.X, 1e-3f);
            Assert.AreEqual(normals[i].Y, decoded.Y, 1e-3f);
            Assert.AreEqual(normals[i].Z, decoded.Z, 1e-3f);
        }
    }

    [TestMethod]
    public void MeshBuilder_OmitsAllWhiteColorStream()
    {
        var builder = new MeshBuilder();
        int a = builder.AddVertex(Vector3.Zero, Vector3.UnitZ, Vector3.One);
        int b = builder.AddVertex(Vector3.UnitX, Vector3.UnitZ, Vector3.One);
        int c = builder.AddVertex(Vector3.UnitY, Vector3.UnitZ, Vector3.One);
        builder.AddTriangle(a, b, c);

        Mesh white = builder.Build();
        Assert.IsFalse(white.HasVertexColors);
        Assert.AreEqual(Vector3.One, white.GetColor(0));

        var colored = new MeshBuilder();
        int d = colored.AddVertex(Vector3.Zero, Vector3.UnitZ, new Vector3(1f, 0.5f, 0.25f));
        int e = colored.AddVertex(Vector3.UnitX, Vector3.UnitZ, new Vector3(1f, 0.5f, 0.25f));
        int f = colored.AddVertex(Vector3.UnitY, Vector3.UnitZ, new Vector3(1f, 0.5f, 0.25f));
        colored.AddTriangle(d, e, f);

        Assert.IsTrue(colored.Build().HasVertexColors);
    }

    [TestMethod]
    public void ReleaseCpuData_KeepsCountsAndBounds()
    {
        Mesh mesh = MeshPrimitives.CreateSphere(2f, 16, 8);
        Vector3 center = mesh.BoundsCenter;
        float radius = mesh.BoundsRadius;
        int vertexCount = mesh.VertexCount;
        int triangleCount = mesh.TriangleCount;

        mesh.ReleaseCpuData();

        Assert.IsTrue(mesh.CpuDataReleased);
        Assert.AreEqual(vertexCount, mesh.VertexCount);
        Assert.AreEqual(triangleCount, mesh.TriangleCount);
        Assert.AreEqual(center, mesh.BoundsCenter);
        Assert.AreEqual(radius, mesh.BoundsRadius);
        Assert.AreEqual(MeshLayout.Indexed, mesh.Layout);
        Assert.ThrowsExactly<InvalidOperationException>(() => _ = mesh.Indices);
        Assert.ThrowsExactly<InvalidOperationException>(() => mesh.GetPosition(0));
    }

    [TestMethod]
    public void CameraZoom_IsNotCappedAtLegacySceneUnits()
    {
        var camera = new Camera
        {
            OrbitTarget = Vector3.Zero,
            OrbitDistance = 800f,
            OrbitYaw = 0f,
            OrbitPitch = 0f,
        };
        camera.ApplyOrbit();

        camera.Zoom(2f);
        Assert.AreEqual(1600f, camera.OrbitDistance, 1e-3f);
        Assert.AreEqual(1600f, camera.Position.Z, 1e-3f);

        camera.Zoom(0.001f);
        Assert.AreEqual(1.6f, camera.OrbitDistance, 1e-3f);
        Assert.AreEqual(1.6f, camera.Position.Z, 1e-3f);

        camera.Zoom(0.01f);
        Assert.AreEqual(0.016f, camera.OrbitDistance, 1e-5f);
        Assert.AreEqual(0.016f, camera.Position.Z, 1e-5f);
    }

    [TestMethod]
    public void CameraOrbit_RebuildsPositionAroundTarget()
    {
        var camera = new Camera
        {
            OrbitTarget = new Vector3(1f, 2f, 3f),
            OrbitDistance = 5f,
            OrbitYaw = 90f,
            OrbitPitch = 0f,
        };

        camera.ApplyOrbit();

        Assert.AreEqual(5f, Vector3.Distance(camera.Position, camera.OrbitTarget), 1e-4f);
        Assert.AreEqual(1f, camera.Target.X, 1e-4f);
        Assert.AreEqual(2f, camera.Target.Y, 1e-4f);
        Assert.AreEqual(3f, camera.Target.Z, 1e-4f);
        Assert.AreEqual(camera.OrbitTarget.X + 5f, camera.Position.X, 1e-3f);
    }

    private static float TransformDepth(in Matrix4x4 projection, float viewZ)
    {
        Vector4 clip = Vector4.Transform(new Vector4(0f, 0f, viewZ, 1f), projection);
        return clip.Z / clip.W;
    }
}
