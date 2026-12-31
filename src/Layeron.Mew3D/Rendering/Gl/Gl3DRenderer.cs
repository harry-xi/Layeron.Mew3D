using System.Numerics;

namespace Layeron.Mew3D;

/// <summary>
/// Draws a <see cref="Scene"/> into the currently bound OpenGL framebuffer with a depth
/// buffer. Owned by a host whose external-write scope has already bound the target FBO and
/// viewport. All GL objects created here belong to the context that was current at
/// <see cref="Initialize"/>.
/// </summary>
internal sealed unsafe class Gl3DRenderer : IDisposable
{
    private const string VertexShaderSource = """
        #version 120
        attribute vec3 aPosition;
        attribute vec3 aNormal;
        attribute vec3 aColor;

        uniform mat4 uModel;
        uniform mat4 uViewProj;
        uniform mat4 uNormalMatrix;

        // 0 = float32, 1 = signed 16-bit with a per-axis scale/bias.
        uniform int uPositionFormat;
        uniform vec3 uPositionScale;
        uniform vec3 uPositionBias;

        // 0 = float32, 1 = two unsigned 16-bit octahedral coordinates in xy.
        uniform int uNormalFormat;

        // 0 = no color stream, so the vertex color is white.
        uniform int uHasVertexColor;

        varying vec3 vWorldPos;
        varying vec3 vNormal;
        varying vec3 vColor;

        vec3 DecodeNormal(vec3 stored)
        {
            if (uNormalFormat == 0)
            {
                return stored;
            }

            vec2 encoded = stored.xy * 2.0 - 1.0;
            vec3 normal = vec3(encoded, 1.0 - abs(encoded.x) - abs(encoded.y));
            float fold = max(-normal.z, 0.0);
            normal.x += normal.x >= 0.0 ? -fold : fold;
            normal.y += normal.y >= 0.0 ? -fold : fold;
            return normalize(normal);
        }

        void main()
        {
            vec3 position = aPosition;
            if (uPositionFormat == 1)
            {
                position = position * uPositionScale + uPositionBias;
            }

            vec4 world = uModel * vec4(position, 1.0);
            vWorldPos = world.xyz;
            vNormal = mat3(uNormalMatrix) * DecodeNormal(aNormal);
            vColor = uHasVertexColor == 1 ? aColor : vec3(1.0);
            gl_Position = uViewProj * world;
        }
        """;

    private const string FragmentShaderSource = """
        #version 120
        uniform vec3 uTint;
        uniform vec3 uLightDir;
        uniform vec3 uLightColor;
        uniform vec3 uAmbient;
        uniform vec3 uCameraPos;
        uniform vec3 uFogColor;
        uniform float uFogStart;
        uniform float uFogEnd;
        uniform float uSpecularStrength;
        uniform float uShininess;

        varying vec3 vWorldPos;
        varying vec3 vNormal;
        varying vec3 vColor;

        void main()
        {
            vec3 n = normalize(vNormal);
            if (!gl_FrontFacing)
            {
                n = -n;
            }

            vec3 toEye = uCameraPos - vWorldPos;
            vec3 eyeDirection = normalize(toEye);
            vec3 lightDirection = normalize(uLightDir);
            vec3 halfway = normalize(lightDirection + eyeDirection);

            float ndl = max(dot(n, lightDirection), 0.0);
            float specular = pow(max(dot(n, halfway), 0.0), uShininess) * uSpecularStrength;

            // Vertex colors are authored in sRGB; convert here so mesh data can be uploaded
            // verbatim instead of keeping a second linearized copy of every large mesh.
            vec3 base = pow(clamp(vColor, vec3(0.0), vec3(1.0)), vec3(2.2)) * uTint;
            vec3 color = base * (uAmbient + uLightColor * ndl) + uLightColor * specular;

            float fog = clamp((length(toEye) - uFogStart) / max(uFogEnd - uFogStart, 0.001), 0.0, 1.0);
            color = mix(color, uFogColor, fog);
            color = pow(max(color, vec3(0.0)), vec3(1.0 / 2.2));
            gl_FragColor = vec4(color, 1.0);
        }
        """;

    private const string BackgroundVertexShaderSource = """
        #version 120
        attribute vec2 aPosition;
        varying float vT;

        void main()
        {
            vT = clamp(aPosition.y * 0.5 + 0.5, 0.0, 1.0);
            gl_Position = vec4(aPosition, 0.999, 1.0);
        }
        """;

    private const string BackgroundFragmentShaderSource = """
        #version 120
        uniform vec3 uTop;
        uniform vec3 uBottom;
        varying float vT;

        void main()
        {
            gl_FragColor = vec4(mix(uBottom, uTop, vT), 1.0);
        }
        """;

    private static readonly float[] s_backgroundQuad =
    [
        -1f, -1f,
         1f, -1f,
         1f,  1f,
        -1f, -1f,
         1f,  1f,
        -1f,  1f,
    ];

    private sealed class GpuMesh
    {
        public uint PositionBuffer;
        public uint NormalBuffer;
        public uint ColorBuffer;
        public uint IndexBuffer;
        public int DrawCount;
        public uint IndexType;
        public bool Indexed;
    }

    private readonly Dictionary<Mesh, GpuMesh> _meshes = new(ReferenceEqualityComparer.Instance);
    private nint _context;
    private uint _program;
    private uint _backgroundProgram;
    private uint _vertexArray;
    private uint _backgroundBuffer;
    private bool _initialized;
    private bool _disposed;

    private int _uModel;
    private int _uViewProj;
    private int _uNormalMatrix;
    private int _uTint;
    private int _uLightDir;
    private int _uLightColor;
    private int _uAmbient;
    private int _uCameraPos;
    private int _uFogColor;
    private int _uFogStart;
    private int _uFogEnd;
    private int _uSpecularStrength;
    private int _uShininess;
    private int _uPositionFormat;
    private int _uPositionScale;
    private int _uPositionBias;
    private int _uNormalFormat;
    private int _uHasVertexColor;
    private int _uBackgroundTop;
    private int _uBackgroundBottom;

    public void Initialize()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_initialized)
        {
            return;
        }

        _context = GlContext.GetCurrentContext();
        Gl.EnsureInitialized();

        _program = BuildProgram(VertexShaderSource, FragmentShaderSource,
            (0, "aPosition"), (1, "aNormal"), (2, "aColor"));
        _backgroundProgram = BuildProgram(BackgroundVertexShaderSource, BackgroundFragmentShaderSource,
            (0, "aPosition"));

        _uModel = Gl.GetUniformLocation(_program, "uModel");
        _uViewProj = Gl.GetUniformLocation(_program, "uViewProj");
        _uNormalMatrix = Gl.GetUniformLocation(_program, "uNormalMatrix");
        _uTint = Gl.GetUniformLocation(_program, "uTint");
        _uLightDir = Gl.GetUniformLocation(_program, "uLightDir");
        _uLightColor = Gl.GetUniformLocation(_program, "uLightColor");
        _uAmbient = Gl.GetUniformLocation(_program, "uAmbient");
        _uCameraPos = Gl.GetUniformLocation(_program, "uCameraPos");
        _uFogColor = Gl.GetUniformLocation(_program, "uFogColor");
        _uFogStart = Gl.GetUniformLocation(_program, "uFogStart");
        _uFogEnd = Gl.GetUniformLocation(_program, "uFogEnd");
        _uSpecularStrength = Gl.GetUniformLocation(_program, "uSpecularStrength");
        _uShininess = Gl.GetUniformLocation(_program, "uShininess");
        _uPositionFormat = Gl.GetUniformLocation(_program, "uPositionFormat");
        _uPositionScale = Gl.GetUniformLocation(_program, "uPositionScale");
        _uPositionBias = Gl.GetUniformLocation(_program, "uPositionBias");
        _uNormalFormat = Gl.GetUniformLocation(_program, "uNormalFormat");
        _uHasVertexColor = Gl.GetUniformLocation(_program, "uHasVertexColor");
        _uBackgroundTop = Gl.GetUniformLocation(_backgroundProgram, "uTop");
        _uBackgroundBottom = Gl.GetUniformLocation(_backgroundProgram, "uBottom");

        Gl.GenVertexArray(out _vertexArray);
        Gl.BindVertexArray(_vertexArray);

        Gl.GenBuffers(1, out _backgroundBuffer);
        Gl.BindBuffer(Gl.GL_ARRAY_BUFFER, _backgroundBuffer);
        fixed (float* pointer = s_backgroundQuad)
        {
            Gl.BufferData(Gl.GL_ARRAY_BUFFER, s_backgroundQuad.Length * sizeof(float), pointer, Gl.GL_STATIC_DRAW);
        }

        Gl.BindBuffer(Gl.GL_ARRAY_BUFFER, 0);
        Gl.BindVertexArray(0);

        if (Gl.CheckError("Gl3DRenderer.Initialize") is { } glError)
        {
            throw new InvalidOperationException("Mew3D GL initialization failed: " + glError);
        }

        _initialized = true;
    }

    public uint CreateDepthAttachment(uint framebuffer, int width, int height, out bool complete, out string? glError)
    {
        EnsureContextCurrent();
        Gl.GenRenderbuffer(out uint renderbuffer);
        Gl.BindRenderbuffer(Gl.GL_RENDERBUFFER, renderbuffer);
        Gl.RenderbufferStorage(Gl.GL_RENDERBUFFER, Gl.GL_DEPTH_COMPONENT24, width, height);

        Gl.BindFramebuffer(Gl.GL_FRAMEBUFFER, framebuffer);
        Gl.FramebufferRenderbuffer(Gl.GL_FRAMEBUFFER, Gl.GL_DEPTH_ATTACHMENT, Gl.GL_RENDERBUFFER, renderbuffer);
        complete = Gl.CheckFramebufferStatus(Gl.GL_FRAMEBUFFER) == Gl.GL_FRAMEBUFFER_COMPLETE;
        glError = Gl.CheckError("Gl3DRenderer.CreateDepthAttachment");

        Gl.BindRenderbuffer(Gl.GL_RENDERBUFFER, 0);
        return renderbuffer;
    }

    public void DeleteDepthAttachment(uint framebuffer, uint renderbuffer)
    {
        EnsureContextCurrent();
        if (framebuffer != 0)
        {
            Gl.BindFramebuffer(Gl.GL_FRAMEBUFFER, framebuffer);
            Gl.FramebufferRenderbuffer(Gl.GL_FRAMEBUFFER, Gl.GL_DEPTH_ATTACHMENT, Gl.GL_RENDERBUFFER, 0);
        }

        Gl.BindRenderbuffer(Gl.GL_RENDERBUFFER, 0);
        if (renderbuffer != 0)
        {
            Gl.DeleteRenderbuffer(renderbuffer);
        }
    }

    /// <summary>
    /// Renders the scene into the currently bound framebuffer. <paramref name="flipY"/> is for
    /// targets whose row 0 is the top of the image (D3D/Direct2D); MewVG and the GDI readback use
    /// the native GL bottom-up orientation and pass false.
    /// </summary>
    public void Render(Scene scene, int width, int height, bool flipY = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_initialized)
        {
            throw new InvalidOperationException("The GL renderer has not been initialized.");
        }

        EnsureContextCurrent();
        Vector3 background = MathUtil.ToVector3(scene.BackgroundBottom);
        Gl.Disable(Gl.GL_SCISSOR_TEST);
        Gl.Disable(Gl.GL_BLEND);
        Gl.Enable(Gl.GL_DEPTH_TEST);
        Gl.DepthFunc(Gl.GL_LEQUAL);
        Gl.DepthMask(true);
        Gl.ColorMask(true, true, true, true);
        Gl.Disable(Gl.GL_CULL_FACE);
        Gl.ClearColor(background.X, background.Y, background.Z, 1f);
        Gl.Clear(Gl.GL_COLOR_BUFFER_BIT | Gl.GL_DEPTH_BUFFER_BIT);

        if (scene.GradientBackground && _backgroundBuffer != 0)
        {
            DrawBackground(scene, flipY);
        }

        Matrix4x4 view = scene.Camera.CreateViewMatrix();
        Matrix4x4 projection = scene.Camera.CreateProjectionMatrix(width / (float)height);
        if (flipY)
        {
            projection *= Matrix4x4.CreateScale(1f, -1f, 1f);
        }

        Matrix4x4 viewProjection = view * projection;
        Vector3 eye = scene.Camera.Position;

        Gl.UseProgram(_program);
        Gl.UniformMatrix4f(_uViewProj, viewProjection);
        Gl.Uniform3f(_uLightDir, scene.LightDirection.X, scene.LightDirection.Y, scene.LightDirection.Z);
        Vector3 lightColor = MathUtil.SrgbToLinear(scene.LightColor);
        Gl.Uniform3f(_uLightColor, lightColor.X, lightColor.Y, lightColor.Z);
        Vector3 ambient = MathUtil.SrgbToLinear(scene.AmbientColor);
        Gl.Uniform3f(_uAmbient, ambient.X, ambient.Y, ambient.Z);
        Gl.Uniform3f(_uCameraPos, eye.X, eye.Y, eye.Z);
        Vector3 fog = MathUtil.SrgbToLinear(scene.FogColor);
        Gl.Uniform3f(_uFogColor, fog.X, fog.Y, fog.Z);
        Gl.Uniform1f(_uFogStart, scene.FogStart);
        Gl.Uniform1f(_uFogEnd, scene.FogEnd);
        Gl.Uniform1f(_uSpecularStrength, scene.SpecularStrength);
        Gl.Uniform1f(_uShininess, MathF.Max(scene.Shininess, 1f));

        Gl.BindVertexArray(_vertexArray);

        // Flipping the projection also reverses the screen-space winding. Declaring clockwise
        // as front keeps both the cull test and gl_FrontFacing consistent with the unflipped case.
        Gl.FrontFace(flipY ? Gl.GL_CW : Gl.GL_CCW);

        foreach (MeshInstance instance in scene.Instances)
        {
            if (!instance.Visible)
            {
                continue;
            }

            Mesh mesh = instance.Mesh;
            if (!mesh.TwoSided)
            {
                Gl.Enable(Gl.GL_CULL_FACE);
                Gl.CullFace(Gl.GL_BACK);
            }
            else
            {
                Gl.Disable(Gl.GL_CULL_FACE);
            }

            Gl.UniformMatrix4f(_uModel, instance.Transform);
            Gl.UniformMatrix4f(_uNormalMatrix, MathUtil.CreateNormalMatrix(instance.Transform));
            Vector3 tint = MathUtil.SrgbToLinear(Vector3.Max(instance.Tint, Vector3.Zero));
            Gl.Uniform3f(_uTint, tint.X, tint.Y, tint.Z);

            bool quantized = mesh.PositionFormat == MeshPositionFormat.Int16;
            bool octahedral = mesh.NormalFormat == MeshNormalFormat.Oct16;
            Gl.Uniform1i(_uPositionFormat, quantized ? 1 : 0);
            Gl.Uniform3f(_uPositionScale, mesh.PositionScale.X, mesh.PositionScale.Y, mesh.PositionScale.Z);
            Gl.Uniform3f(_uPositionBias, mesh.PositionBias.X, mesh.PositionBias.Y, mesh.PositionBias.Z);
            Gl.Uniform1i(_uNormalFormat, octahedral ? 1 : 0);
            Gl.Uniform1i(_uHasVertexColor, mesh.HasVertexColors ? 1 : 0);

            GpuMesh gpuMesh = GetOrCreateMesh(mesh);

            Gl.BindBuffer(Gl.GL_ARRAY_BUFFER, gpuMesh.PositionBuffer);
            Gl.EnableVertexAttribArray(0);
            if (quantized)
            {
                Gl.VertexAttribPointer(0, 3, Gl.GL_SHORT, false, 3 * sizeof(short), 0);
            }
            else
            {
                Gl.VertexAttribPointer(0, 3, Gl.GL_FLOAT, false, 3 * sizeof(float), 0);
            }

            Gl.BindBuffer(Gl.GL_ARRAY_BUFFER, gpuMesh.NormalBuffer);
            Gl.EnableVertexAttribArray(1);
            if (octahedral)
            {
                Gl.VertexAttribPointer(1, 2, Gl.GL_UNSIGNED_SHORT, true, 2 * sizeof(ushort), 0);
            }
            else
            {
                Gl.VertexAttribPointer(1, 3, Gl.GL_FLOAT, false, 3 * sizeof(float), 0);
            }

            if (mesh.HasVertexColors && gpuMesh.ColorBuffer != 0)
            {
                Gl.BindBuffer(Gl.GL_ARRAY_BUFFER, gpuMesh.ColorBuffer);
                Gl.EnableVertexAttribArray(2);
                Gl.VertexAttribPointer(2, 3, Gl.GL_FLOAT, false, 3 * sizeof(float), 0);
            }
            else
            {
                Gl.DisableVertexAttribArray(2);
            }

            if (gpuMesh.Indexed)
            {
                Gl.BindBuffer(Gl.GL_ELEMENT_ARRAY_BUFFER, gpuMesh.IndexBuffer);
                Gl.DrawElements(Gl.GL_TRIANGLES, gpuMesh.DrawCount, gpuMesh.IndexType, 0);
            }
            else
            {
                Gl.DrawArrays(Gl.GL_TRIANGLES, 0, gpuMesh.DrawCount);
            }
        }

        Gl.Disable(Gl.GL_CULL_FACE);
        Gl.RestoreMewVGState();

        if (Gl.CheckError("Gl3DRenderer.Render") is { } glError)
        {
            throw new InvalidOperationException("Mew3D GL rendering failed: " + glError);
        }
    }

    private void DrawBackground(Scene scene, bool flipY)
    {
        Gl.Disable(Gl.GL_DEPTH_TEST);
        Gl.DepthMask(false);
        Gl.Disable(Gl.GL_CULL_FACE);
        Gl.Disable(Gl.GL_BLEND);

        Vector3 top = MathUtil.ToVector3(scene.BackgroundTop);
        Vector3 bottom = MathUtil.ToVector3(scene.BackgroundBottom);
        if (flipY)
        {
            (top, bottom) = (bottom, top);
        }

        Gl.UseProgram(_backgroundProgram);
        Gl.Uniform3f(_uBackgroundTop, top.X, top.Y, top.Z);
        Gl.Uniform3f(_uBackgroundBottom, bottom.X, bottom.Y, bottom.Z);

        Gl.BindVertexArray(_vertexArray);
        Gl.BindBuffer(Gl.GL_ARRAY_BUFFER, _backgroundBuffer);
        Gl.EnableVertexAttribArray(0);
        Gl.VertexAttribPointer(0, 2, Gl.GL_FLOAT, false, 2 * sizeof(float), 0);
        Gl.DrawArrays(Gl.GL_TRIANGLES, 0, 6);
        Gl.DisableVertexAttribArray(0);

        Gl.DepthMask(true);
        Gl.Enable(Gl.GL_DEPTH_TEST);
    }

    private GpuMesh GetOrCreateMesh(Mesh mesh)
    {
        if (_meshes.TryGetValue(mesh, out GpuMesh? existing))
        {
            return existing;
        }

        if (mesh.CpuDataReleased)
        {
            throw new InvalidOperationException(
                "The mesh CPU arrays were released before the first GPU upload. Recreate the mesh from storage.");
        }

        var gpuMesh = new GpuMesh();

        Gl.GenBuffers(1, out gpuMesh.PositionBuffer);
        Gl.BindBuffer(Gl.GL_ARRAY_BUFFER, gpuMesh.PositionBuffer);
        if (mesh.PositionFormat == MeshPositionFormat.Int16)
        {
            short[] positions = mesh.PositionInt16Array!;
            fixed (short* pointer = positions)
            {
                Gl.BufferData(
                    Gl.GL_ARRAY_BUFFER, positions.Length * sizeof(short), pointer, Gl.GL_STATIC_DRAW);
            }
        }
        else
        {
            float[] positions = mesh.PositionFloatArray!;
            fixed (float* pointer = positions)
            {
                Gl.BufferData(
                    Gl.GL_ARRAY_BUFFER, positions.Length * sizeof(float), pointer, Gl.GL_STATIC_DRAW);
            }
        }

        Gl.GenBuffers(1, out gpuMesh.NormalBuffer);
        Gl.BindBuffer(Gl.GL_ARRAY_BUFFER, gpuMesh.NormalBuffer);
        if (mesh.NormalFormat == MeshNormalFormat.Oct16)
        {
            ushort[] normals = mesh.NormalOct16Array!;
            fixed (ushort* pointer = normals)
            {
                Gl.BufferData(
                    Gl.GL_ARRAY_BUFFER, normals.Length * sizeof(ushort), pointer, Gl.GL_STATIC_DRAW);
            }
        }
        else
        {
            float[] normals = mesh.NormalFloatArray!;
            fixed (float* pointer = normals)
            {
                Gl.BufferData(
                    Gl.GL_ARRAY_BUFFER, normals.Length * sizeof(float), pointer, Gl.GL_STATIC_DRAW);
            }
        }

        if (mesh.ColorFloatArray is { } colors)
        {
            Gl.GenBuffers(1, out gpuMesh.ColorBuffer);
            Gl.BindBuffer(Gl.GL_ARRAY_BUFFER, gpuMesh.ColorBuffer);
            fixed (float* pointer = colors)
            {
                Gl.BufferData(
                    Gl.GL_ARRAY_BUFFER, colors.Length * sizeof(float), pointer, Gl.GL_STATIC_DRAW);
            }
        }

        int[]? indices = mesh.IndexArray;
        if (indices is null)
        {
            // A soup draws its vertices directly; there is no index buffer to allocate or upload.
            gpuMesh.Indexed = false;
            gpuMesh.DrawCount = mesh.VertexCount;
        }
        else
        {
            gpuMesh.Indexed = true;
            gpuMesh.DrawCount = indices.Length;
            Gl.GenBuffers(1, out gpuMesh.IndexBuffer);
            Gl.BindBuffer(Gl.GL_ELEMENT_ARRAY_BUFFER, gpuMesh.IndexBuffer);

            // Small meshes keep the narrower index type on the GPU; large meshes use 32-bit indices
            // so a single mesh can address millions of vertices.
            if (mesh.VertexCount <= ushort.MaxValue + 1)
            {
                var indices16 = new ushort[indices.Length];
                for (int i = 0; i < indices16.Length; i++)
                {
                    indices16[i] = (ushort)indices[i];
                }

                fixed (ushort* pointer = indices16)
                {
                    Gl.BufferData(
                        Gl.GL_ELEMENT_ARRAY_BUFFER,
                        indices16.Length * sizeof(ushort),
                        pointer,
                        Gl.GL_STATIC_DRAW);
                }

                gpuMesh.IndexType = Gl.GL_UNSIGNED_SHORT;
            }
            else
            {
                fixed (int* pointer = indices)
                {
                    Gl.BufferData(
                        Gl.GL_ELEMENT_ARRAY_BUFFER,
                        indices.Length * sizeof(int),
                        pointer,
                        Gl.GL_STATIC_DRAW);
                }

                gpuMesh.IndexType = Gl.GL_UNSIGNED_INT;
            }
        }

        Gl.BindBuffer(Gl.GL_ARRAY_BUFFER, 0);
        _meshes[mesh] = gpuMesh;

        if (mesh.ReleaseCpuDataAfterUpload)
        {
            mesh.ReleaseCpuData();
        }

        return gpuMesh;
    }

    private static uint BuildProgram(string vertexSource, string fragmentSource, params (uint Index, string Name)[] attributes)
    {
        uint vertexShader = CompileShader(Gl.GL_VERTEX_SHADER, vertexSource);
        uint fragmentShader = CompileShader(Gl.GL_FRAGMENT_SHADER, fragmentSource);
        uint program = Gl.CreateProgram();
        Gl.AttachShader(program, vertexShader);
        Gl.AttachShader(program, fragmentShader);

        foreach ((uint index, string name) in attributes)
        {
            Gl.BindAttribLocation(program, index, name);
        }

        Gl.LinkProgram(program);
        Gl.DeleteShader(vertexShader);
        Gl.DeleteShader(fragmentShader);
        string? glError = Gl.CheckError("Gl3DRenderer.LinkProgram");

        if (Gl.GetProgram(program, Gl.GL_LINK_STATUS) == 0)
        {
            string log = Gl.GetProgramInfoLog(program);
            Gl.DeleteProgram(program);
            string detail = glError is null ? log : $"{log} ({glError})";
            throw new InvalidOperationException("Mew3D shader program failed to link: " + detail);
        }

        if (glError is not null)
        {
            Gl.DeleteProgram(program);
            throw new InvalidOperationException("Mew3D shader program linking reported an OpenGL error: " + glError);
        }

        return program;
    }

    private static uint CompileShader(uint type, string source)
    {
        uint shader = Gl.CreateShader(type);
        Gl.ShaderSource(shader, source);
        Gl.CompileShader(shader);
        string? glError = Gl.CheckError("Gl3DRenderer.CompileShader");
        if (Gl.GetShader(shader, Gl.GL_COMPILE_STATUS) == 0)
        {
            string log = Gl.GetShaderInfoLog(shader);
            Gl.DeleteShader(shader);
            string detail = glError is null ? log : $"{log} ({glError})";
            throw new InvalidOperationException("Mew3D shader failed to compile: " + detail);
        }

        if (glError is not null)
        {
            Gl.DeleteShader(shader);
            throw new InvalidOperationException("Mew3D shader compilation reported an OpenGL error: " + glError);
        }

        return shader;
    }

    private void EnsureContextCurrent()
    {
        if (_context != 0 && !GlContext.IsCurrent(_context))
        {
            throw new InvalidOperationException(
                "The OpenGL context that owns the Mew3D renderer is not current on this thread.");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_context != 0 && !GlContext.IsCurrent(_context))
        {
            // Deleting names while another context is current could hit unrelated objects in that
            // context; the owning context reclaims its objects when it is destroyed.
            _meshes.Clear();
            _vertexArray = 0;
            _backgroundBuffer = 0;
            _program = 0;
            _backgroundProgram = 0;
            _initialized = false;
            return;
        }

        foreach (GpuMesh mesh in _meshes.Values)
        {
            if (mesh.PositionBuffer != 0)
            {
                Gl.DeleteBuffer(mesh.PositionBuffer);
            }

            if (mesh.NormalBuffer != 0)
            {
                Gl.DeleteBuffer(mesh.NormalBuffer);
            }

            if (mesh.ColorBuffer != 0)
            {
                Gl.DeleteBuffer(mesh.ColorBuffer);
            }

            if (mesh.IndexBuffer != 0)
            {
                Gl.DeleteBuffer(mesh.IndexBuffer);
            }
        }

        _meshes.Clear();

        if (_backgroundBuffer != 0)
        {
            Gl.DeleteBuffer(_backgroundBuffer);
        }

        if (_vertexArray != 0)
        {
            Gl.DeleteVertexArray(_vertexArray);
        }

        if (_program != 0)
        {
            Gl.DeleteProgram(_program);
        }

        if (_backgroundProgram != 0)
        {
            Gl.DeleteProgram(_backgroundProgram);
        }

        _vertexArray = 0;
        _backgroundBuffer = 0;
        _program = 0;
        _backgroundProgram = 0;
    }
}
