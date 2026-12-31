using System.Numerics;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Headless;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Layeron.Mew3D;
using Layeron.Mew3D.Windows;

namespace Layeron.Mew3D.Test;

/// <summary>
/// End-to-end checks on MewUI's offscreen headless host: the control must produce a frame through
/// the zero-copy GL path.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class HeadlessRenderTests
{
    [TestMethod]
    public void Auto_UsesGpuZeroCopy_OnSupportedBackend()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
        {
            Assert.Inconclusive("The offscreen GPU host is tested on Windows and Linux.");
        }

        var gpu = CreateView(CreateScene());
        try
        {
            gpu.Session.RunJobs();
            HeadlessFrame frame = gpu.Session.Run(gpu.Window.CaptureFrame);

            StringAssert.StartsWith(gpu.View.PathDescription, "GPU zero-copy", gpu.View.PathDescription);
            Assert.AreEqual(320, frame.Width);
            Assert.AreEqual(240, frame.Height);
            AssertCentralObject(frame);
        }
        finally
        {
            gpu.Session.Dispose();
        }
    }

    [TestMethod]
    public void SoupQuantized_RendersNonIndexedVerticesThroughTheDecoders()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
        {
            Assert.Inconclusive("The offscreen GPU host is tested on Windows and Linux.");
        }

        // Expand an indexed cube into a soup, quantize the positions and pack the normals. This
        // exercises the non-indexed draw path and both vertex decoders in one frame.
        Mesh cube = MeshPrimitives.CreateCube(1.8f);
        int[] indices = cube.Indices!;
        var positions = new float[indices.Length * 3];
        var normals = new float[indices.Length * 3];
        for (int i = 0; i < indices.Length; i++)
        {
            Vector3 position = cube.GetPosition(indices[i]);
            Vector3 normal = cube.GetNormal(indices[i]);
            positions[i * 3] = position.X;
            positions[i * 3 + 1] = position.Y;
            positions[i * 3 + 2] = position.Z;
            normals[i * 3] = normal.X;
            normals[i * 3 + 1] = normal.Y;
            normals[i * 3 + 2] = normal.Z;
        }

        MeshEncoding.QuantizePositions(positions, out short[] quantized, out Vector3 scale, out Vector3 bias);
        Mesh soup = Mesh.FromOwnedStreams(
            quantized,
            scale,
            bias,
            MeshEncoding.EncodeOctahedralNormals(normals),
            indices: null,
            colors: null);
        soup.ReleaseCpuDataAfterUpload = true;

        var gpu = CreateView(CreateScene(soup, new Vector3(1f, 0.25f, 0.1f)));
        try
        {
            gpu.Session.RunJobs();
            HeadlessFrame frame = gpu.Session.Run(gpu.Window.CaptureFrame);

            StringAssert.StartsWith(gpu.View.PathDescription, "GPU zero-copy", gpu.View.PathDescription);
            AssertCentralObject(frame);
            Assert.IsTrue(soup.CpuDataReleased, "the renderer should release CPU data after the upload");

            // The GPU buffers stay cached; a later frame must not need the released arrays again.
            HeadlessFrame second = gpu.Session.Run(gpu.Window.CaptureFrame);
            AssertCentralObject(second);
        }
        finally
        {
            gpu.Session.Dispose();
        }
    }

    [TestMethod]
    public void Resize_RebuildsTheGpuSurface()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
        {
            Assert.Inconclusive("The offscreen GPU host is tested on Windows and Linux.");
        }

        RegisterBackend();
        using var session = HeadlessSession.Start(new HeadlessOptions
        {
            Rendering = HeadlessRendering.Offscreen,
            Dpi = 96,
            Clock = HeadlessClock.Virtual,
        });

        (Window Window, Mew3DView View) = session.Run(() =>
        {
            var view = new Mew3DView
            {
                Scene = CreateScene(),
                ContinuousAnimation = false,
            };

            var window = new Window
            {
                WindowSize = WindowSize.Fixed(320, 240),
                Content = view,
            };
            window.Show();
            return (window, view);
        });

        session.RunJobs();
        HeadlessFrame first = session.Run(Window.CaptureFrame);
        Assert.AreEqual(320, first.Width);

        session.Run(() => Window.WindowSize = WindowSize.Fixed(400, 300));
        session.RunJobs();
        HeadlessFrame second = session.Run(Window.CaptureFrame);

        Assert.AreEqual(400, second.Width);
        Assert.AreEqual(300, second.Height);
        StringAssert.StartsWith(View.PathDescription, "GPU zero-copy", View.PathDescription);
        AssertCentralObject(second);
    }

    [TestMethod]
    public void Resize_KeepsRendererAndReleasedCpuMeshBuffers()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
        {
            Assert.Inconclusive("The offscreen GPU host is tested on Windows and Linux.");
        }

        Mesh mesh = MeshPrimitives.CreateCube(1.8f);
        mesh.ReleaseCpuDataAfterUpload = true;
        var gpu = CreateView(CreateScene(mesh, new Vector3(1f, 0.25f, 0.1f)));
        try
        {
            gpu.Session.RunJobs();
            HeadlessFrame first = gpu.Session.Run(gpu.Window.CaptureFrame);

            StringAssert.StartsWith(gpu.View.PathDescription, "GPU zero-copy", gpu.View.PathDescription);
            AssertCentralObject(first);
            Assert.IsTrue(mesh.CpuDataReleased, "the renderer should release CPU data after the first upload");

            gpu.Session.Run(() => gpu.Window.WindowSize = WindowSize.Fixed(400, 300));
            gpu.Session.RunJobs();
            HeadlessFrame second = gpu.Session.Run(gpu.Window.CaptureFrame);

            Assert.AreEqual(400, second.Width);
            Assert.AreEqual(300, second.Height);
            StringAssert.StartsWith(gpu.View.PathDescription, "GPU zero-copy", gpu.View.PathDescription);
            AssertCentralObject(second);
            Assert.IsTrue(mesh.CpuDataReleased, "the resize must reuse the uploaded GPU buffers");
        }
        finally
        {
            gpu.Session.Dispose();
        }
    }

    private static void AssertCentralObject(HeadlessFrame frame)
    {
        Color corner = frame.GetPixel(3, 3);
        Color center = frame.GetPixel(frame.Width / 2, frame.Height / 2);
        Assert.AreNotEqual(corner.ToArgb(), center.ToArgb(), "the 3D object did not cover the center pixel");
        Assert.IsGreaterThan(center.B, center.R, $"expected the warm cube at the center, got {center}");
    }

    private static (HeadlessSession Session, Window Window, Mew3DView View) CreateView(Scene scene)
    {
        RegisterBackend();

        HeadlessSession session;
        try
        {
            session = HeadlessSession.Start(new HeadlessOptions
            {
                Rendering = HeadlessRendering.Offscreen,
                Dpi = 96,
                Clock = HeadlessClock.Virtual,
            });
        }
        catch (InvalidOperationException ex) when (OperatingSystem.IsWindows())
        {
            // Some Windows test hosts run without an interactive desktop; the WGL worker
            // context cannot be made current there. The capture tool covers this path in a
            // normal desktop process, and the Linux run covers it offscreen through EGL.
            Assert.Inconclusive("The Windows headless GL worker could not start in this test host: " + ex.Message);
            throw;
        }

        (Window Window, Mew3DView View) pair = session.Run(() =>
        {
            var view = new Mew3DView
            {
                Scene = scene,
                ContinuousAnimation = false,
            };

            var window = new Window
            {
                WindowSize = WindowSize.Fixed(320, 240),
                Content = view,
            };
            window.Show();
            return (window, view);
        });

        return (session, pair.Window, pair.View);
    }

    private static Scene CreateScene()
        => CreateScene(MeshPrimitives.CreateCube(1.8f), new Vector3(1f, 0.25f, 0.1f));

    private static Scene CreateScene(Mesh mesh, Vector3 tint)
    {
        var scene = new Scene
        {
            BackgroundTop = Color.FromRgb(6, 9, 18),
            BackgroundBottom = Color.FromRgb(6, 9, 18),
            GradientBackground = false,
            AmbientColor = Vector3.One * 0.5f,
            LightColor = Vector3.One * 0.5f,
            SpecularStrength = 0f,
            FogStart = 1000f,
            FogEnd = 1001f,
        };

        scene.Camera.Position = new Vector3(0f, 0f, 5f);
        scene.Camera.Target = Vector3.Zero;
        scene.Camera.FieldOfView = 45f;
        scene.Camera.NearPlane = 0.1f;
        scene.Camera.FarPlane = 100f;
        scene.Add(mesh, tint);
        return scene;
    }

    private static bool s_registered;

    private static void RegisterBackend()
    {
        if (s_registered)
        {
            return;
        }

        s_registered = true;

        if (OperatingSystem.IsWindows())
        {
            // The Windows test covers the Direct2D zero-copy host; MewVG.Win32 and GDI are
            // exercised by tools/Layeron.Mew3D.Capture with --backend vg / --backend gdi.
            Direct2DBackend.Register();
            Windows3DInterop.Register();
        }
        else
        {
            MewVGX11Backend.Register();
        }
    }
}
