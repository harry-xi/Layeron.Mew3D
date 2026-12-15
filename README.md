# Layeron.Mew3D

An independent 3D view control for [MewUI](https://github.com/aprillz/MewUI). It is not part of
MewUI and is not maintained by the MewUI authors.

`Mew3DView` is a `FrameworkElement` that renders a depth-tested OpenGL scene into the GPU surface the
active MewUI backend already owns. If the backend has no usable 3D host, the control draws nothing
and reports why in `PathDescription` / `LastError`; there is no CPU fallback.

![Mew3DView on Windows with MewVG.Win32](docs/images/windows-gpu.png)

## Requirements

- .NET 8 or .NET 10.
- MewUI 0.23.0 from NuGet; `Directory.Build.props` pins `MewUIVersion`.
- Windows: `MewVG.Win32`, `Direct2D` or `GDI`. Linux: `MewVG.X11` (GLX or EGL). macOS is not
  supported, and `Mew3DView` is annotated `[UnsupportedOSPlatform("macos")]`.

## Quick start

Reference the library, and the optional Windows hosts:

```xml
<ProjectReference Include="..\Layeron.Mew3D\src\Layeron.Mew3D\Layeron.Mew3D.csproj" />
<ProjectReference Include="..\Layeron.Mew3D\src\Layeron.Mew3D.Windows\Layeron.Mew3D.Windows.csproj" />
```

Register the platform and a backend. `Windows3DInterop` is required for Direct2D and GDI only:

```csharp
Win32Platform.Register();            // X11Platform.Register() on Linux
MewVGWin32Backend.Register();        // or Direct2DBackend / GdiBackend
Windows3DInterop.Register();
```

Build a scene and show it:

```csharp
using Aprillz.MewUI;
using Layeron.Mew3D;
using System.Numerics;

var scene = new Scene();
scene.Camera.OrbitTarget = new Vector3(0, 1, 0);
scene.Camera.OrbitDistance = 8;
scene.Camera.ApplyOrbit();
scene.Add(MeshPrimitives.CreateGrid(40, 40), Vector3.One);
var cube = scene.Add(MeshPrimitives.CreateCube(1), new Vector3(1f, 0.55f, 0.22f),
    Matrix4x4.CreateTranslation(-1.5f, 1.1f, 0));

var view = new Mew3DView { Scene = scene };
double angle = 0;
view.UpdateScene += (_, dt) =>
{
    angle += dt;
    cube.Transform = Matrix4x4.CreateFromYawPitchRoll((float)angle, 0, 0)
        * Matrix4x4.CreateTranslation(-1.5f, 1.1f, 0);
};

Application.Run(new Window
{
    Title = "Layeron.Mew3D",
    WindowSize = WindowSize.Resizable(1100, 720),
    Content = view,
});
```

## Backends

| Backend | 3D path |
|---|---|
| `MewVG.Win32` | GPU zero-copy into the MewVG texture |
| `Direct2D` | GPU zero-copy through `WGL_NV_DX_interop` |
| `Gdi` | GPU render and one readback per frame |
| `MewVG.X11` | GPU zero-copy (GLX windows, EGL surfaceless) |

Direct2D needs driver support for `WGL_NV_DX_interop`. Without `Windows3DInterop.Register()`,
Direct2D and GDI have no 3D host.

## Build, test, run

```bash
dotnet build Layeron.Mew3D.slnx
dotnet test tests/Layeron.Mew3D.Test/Layeron.Mew3D.Test.csproj

dotnet run --project samples/Layeron.Mew3D.Sample          # --d2d, --gdi, --stl <file>
dotnet run --project tools/Layeron.Mew3D.Capture -- --backend vg --out capture.ppm
```

## API at a glance

- `Mew3DView`: `Scene`, `ContinuousAnimation`, `UpdateScene`, `EnableOrbitControls`,
  `PathDescription`, `LastError`, `ResetGpuPath()`.
- `Scene`: camera, mesh instances, lighting, fog and background gradient.
- `Mesh`: interleaved, planar, quantized or owned streams; 32-bit indices; soups without index
  buffers.
- `MeshPrimitives`, `MeshBuilder`, `StlLoader` (binary and ASCII STL), `Mesh.ReleaseCpuData()`.
- Custom hosts: implement `IMew3DSurfaceHostProvider` and register it with `Mew3DInterop`.

Meshes are untextured; there is no PBR, shadow mapping, skinning or glTF import. Split very large
models into chunks.

MIT licensed. See [LICENSE](LICENSE).
