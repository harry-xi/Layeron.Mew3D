using System.Numerics;

using Layeron.Mew3D;

namespace Layeron.Mew3D.Sample;

/// <summary>Displays a single imported STL mesh with automatic camera framing and optional rotation.</summary>
internal sealed class StlScene
{
    private readonly MeshInstance _model;
    private readonly Vector3 _pivot;
    private double _time;

    public StlScene(Mesh mesh)
    {
        Scene = new Scene();
        DemoScene.ConfigureScene(Scene);
        _pivot = mesh.BoundsCenter;
        _model = Scene.Add(mesh, Vector3.One);
        FrameCamera(mesh);

        View = new Mew3DView { Scene = Scene, ContinuousAnimation = true };
        View.UpdateScene += (_, delta) => Update(delta);
    }

    public Scene Scene { get; }

    public Mew3DView View { get; }

    public bool Animate { get; set; } = true;

    private void Update(double delta)
    {
        if (!Animate)
        {
            return;
        }

        _time += delta;
        float angle = (float)(_time * 0.45);
        _model.Transform = Matrix4x4.CreateTranslation(-_pivot)
            * Matrix4x4.CreateFromAxisAngle(Vector3.UnitY, angle)
            * Matrix4x4.CreateTranslation(_pivot);
    }

    private void FrameCamera(Mesh mesh)
    {
        float radius = MathF.Max(mesh.BoundsRadius, 1e-3f);
        Camera camera = Scene.Camera;
        camera.OrbitTarget = mesh.BoundsCenter;
        camera.OrbitDistance = radius * 3f;
        camera.OrbitYaw = 32f;
        camera.OrbitPitch = 20f;
        camera.ApplyOrbit();
        camera.NearPlane = MathF.Max(radius / 500f, 1e-3f);
        camera.FarPlane = MathF.Max(radius * 20f, 10f);

        // Keep the imported model out of the fog band regardless of its unit scale.
        Scene.FogStart = radius * 10f;
        Scene.FogEnd = radius * 20f;
    }
}
