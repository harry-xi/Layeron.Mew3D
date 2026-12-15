using System.Numerics;

using Aprillz.MewUI;

using Layeron.Mew3D;

namespace Layeron.Mew3D.Sample;

/// <summary>A small animated scene shared by the interactive sample and the headless capture tool.</summary>
internal sealed class DemoScene
{
    private readonly MeshInstance _cube;
    private readonly MeshInstance _sphere;
    private readonly MeshInstance _torus;
    private readonly MeshInstance _cylinder;
    private readonly List<MeshInstance> _orbiters = new();

    public DemoScene()
    {
        Scene = new Scene();
        ConfigureScene(Scene);

        Mesh floorMesh = MeshPrimitives.CreatePlane(100f, new Vector3(0.09f, 0.11f, 0.17f), "Floor");
        Mesh gridMesh = MeshPrimitives.CreateGrid(46f, 46, 0.022f, new Vector3(0.25f, 0.33f, 0.48f), "Grid");
        Mesh cubeMesh = MeshPrimitives.CreateCube(1f, color: null, "Cube");
        Mesh sphereMesh = MeshPrimitives.CreateSphere(0.85f, 36, 20, color: null, "Sphere");
        Mesh torusMesh = MeshPrimitives.CreateTorus(1.05f, 0.30f, 44, 20, color: null, "Torus");
        Mesh cylinderMesh = MeshPrimitives.CreateCylinder(0.42f, 1.35f, 32, color: null, "Cylinder");
        Mesh smallCubeMesh = MeshPrimitives.CreateCube(0.42f, color: null, "SmallCube");

        Scene.Add(floorMesh, Vector3.One, Matrix4x4.CreateTranslation(0f, -0.01f, 0f));
        Scene.Add(gridMesh, Vector3.One);

        _cube = Scene.Add(cubeMesh, new Vector3(1.00f, 0.55f, 0.22f));
        _sphere = Scene.Add(sphereMesh, new Vector3(0.25f, 0.68f, 1.00f));
        _torus = Scene.Add(torusMesh, new Vector3(0.34f, 0.90f, 0.46f));
        _cylinder = Scene.Add(cylinderMesh, new Vector3(0.92f, 0.32f, 0.48f));

        for (int i = 0; i < 7; i++)
        {
            var orbiter = Scene.Add(smallCubeMesh, i % 2 == 0
                ? new Vector3(0.45f, 0.75f, 1.00f)
                : new Vector3(0.95f, 0.62f, 0.30f));
            _orbiters.Add(orbiter);
        }

        View = new Mew3DView { Scene = Scene, ContinuousAnimation = true };
        View.UpdateScene += (_, delta) => Update(delta);
        UpdateInstances();
    }

    public Scene Scene { get; }

    public Mew3DView View { get; }

    public bool Animate { get; set; } = true;

    public double Time { get; private set; }

    public void Update(double delta)
    {
        if (!Animate)
        {
            return;
        }

        Time += delta;
        UpdateInstances();
    }

    private void UpdateInstances()
    {
        float t = (float)Time;

        _cube.Transform = Matrix4x4.CreateScale(1.05f)
            * Matrix4x4.CreateFromYawPitchRoll(t * 0.65f, t * 0.35f, 0f)
            * Matrix4x4.CreateTranslation(-1.75f, 1.15f, 0.15f);

        _sphere.Transform = Matrix4x4.CreateTranslation(0.15f, 1.0f + MathF.Sin(t * 1.4f) * 0.18f, 0.65f);

        _torus.Transform = Matrix4x4.CreateFromYawPitchRoll(t * 0.50f, t * 0.9f, 0f)
            * Matrix4x4.CreateTranslation(2.05f, 1.35f, -0.35f);

        _cylinder.Transform = Matrix4x4.CreateFromYawPitchRoll(0f, t * 0.55f, t * 0.15f)
            * Matrix4x4.CreateTranslation(3.15f, 0.68f, 1.25f);

        for (int i = 0; i < _orbiters.Count; i++)
        {
            float angle = MathF.Tau * i / _orbiters.Count + t * 0.32f;
            const float radius = 2.9f;
            _orbiters[i].Transform = Matrix4x4.CreateScale(0.8f)
                * Matrix4x4.CreateFromYawPitchRoll(angle, t * 0.8f, 0f)
                * Matrix4x4.CreateTranslation(MathF.Cos(angle) * radius, 0.35f, MathF.Sin(angle) * radius);
        }

        Scene.LightDirection = Vector3.Normalize(new Vector3(
            MathF.Cos(t * 0.18f) * 0.6f,
            0.95f,
            MathF.Sin(t * 0.18f) * 0.6f));
    }

    internal static void ConfigureScene(Scene scene)
    {
        Camera camera = scene.Camera;
        camera.OrbitTarget = new Vector3(0f, 1.05f, 0f);
        camera.OrbitDistance = 8.2f;
        camera.OrbitYaw = 12f;
        camera.OrbitPitch = 18f;
        camera.ApplyOrbit();
        camera.FieldOfView = 42f;
        camera.FarPlane = 150f;

        scene.BackgroundTop = Color.FromRgb(12, 17, 31);
        scene.BackgroundBottom = Color.FromRgb(46, 67, 108);
        scene.FogColor = new Vector3(46f / 255f, 67f / 255f, 108f / 255f);
        scene.FogStart = 20f;
        scene.FogEnd = 48f;
        scene.LightDirection = Vector3.Normalize(new Vector3(0.55f, 0.95f, 0.35f));
        scene.LightColor = new Vector3(1.0f, 0.96f, 0.88f);
        scene.AmbientColor = new Vector3(0.24f, 0.29f, 0.40f);
        scene.SpecularStrength = 0.42f;
        scene.Shininess = 56f;
    }
}
