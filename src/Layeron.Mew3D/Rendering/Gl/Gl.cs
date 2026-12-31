using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Layeron.Mew3D;

/// <summary>
/// Minimal OpenGL entry-point table. Desktop GL is already owned by MewUI's MewVG backends, so
/// Mew3D only loads the functions it uses and never creates a context of its own.
/// </summary>
internal static unsafe class Gl
{
    public const uint GL_NO_ERROR = 0;
    public const uint GL_COLOR_BUFFER_BIT = 0x00004000;
    public const uint GL_DEPTH_BUFFER_BIT = 0x00000100;
    public const uint GL_DEPTH_TEST = 0x0B71;
    public const uint GL_LEQUAL = 0x0203;
    public const uint GL_CULL_FACE = 0x0B44;
    public const uint GL_BACK = 0x0405;
    public const uint GL_CCW = 0x0901;
    public const uint GL_CW = 0x0900;
    public const uint GL_BLEND = 0x0BE2;
    public const uint GL_SCISSOR_TEST = 0x0C11;
    public const uint GL_ONE = 0x0001;
    public const uint GL_ONE_MINUS_SRC_ALPHA = 0x0303;
    public const uint GL_TEXTURE_2D = 0x0DE1;
    public const uint GL_TEXTURE0 = 0x84C0;
    public const uint GL_RGBA = 0x1908;
    public const uint GL_RGBA8 = 0x8058;
    public const uint GL_BGRA = 0x80E1;
    public const uint GL_UNSIGNED_INT_8_8_8_8_REV = 0x8367;
    public const uint GL_PACK_ALIGNMENT = 0x0D05;
    public const uint GL_UNPACK_ALIGNMENT = 0x0CF5;
    public const uint GL_TEXTURE_MIN_FILTER = 0x2801;
    public const uint GL_TEXTURE_MAG_FILTER = 0x2800;
    public const uint GL_TEXTURE_WRAP_S = 0x2802;
    public const uint GL_TEXTURE_WRAP_T = 0x2803;
    public const uint GL_LINEAR = 0x2601;
    public const uint GL_CLAMP_TO_EDGE = 0x812F;
    public const uint GL_ARRAY_BUFFER = 0x8892;
    public const uint GL_ELEMENT_ARRAY_BUFFER = 0x8893;
    public const uint GL_STATIC_DRAW = 0x88E4;
    public const uint GL_FLOAT = 0x1406;
    public const uint GL_SHORT = 0x1402;
    public const uint GL_UNSIGNED_BYTE = 0x1401;
    public const uint GL_UNSIGNED_SHORT = 0x1403;
    public const uint GL_UNSIGNED_INT = 0x1405;
    public const uint GL_TRIANGLES = 0x0004;
    public const uint GL_VERTEX_SHADER = 0x8B31;
    public const uint GL_FRAGMENT_SHADER = 0x8B30;
    public const uint GL_COMPILE_STATUS = 0x8B81;
    public const uint GL_LINK_STATUS = 0x8B82;
    public const uint GL_INFO_LOG_LENGTH = 0x8B84;
    public const uint GL_FRAMEBUFFER = 0x8D40;
    public const uint GL_RENDERBUFFER = 0x8D41;
    public const uint GL_COLOR_ATTACHMENT0 = 0x8CE0;
    public const uint GL_DEPTH_ATTACHMENT = 0x8D00;
    public const uint GL_DEPTH_COMPONENT24 = 0x81A6;
    public const uint GL_FRAMEBUFFER_COMPLETE = 0x8CD5;
    public const uint GL_VERSION = 0x1F02;
    public const uint GL_RENDERER = 0x1F01;
    public const uint GL_VENDOR = 0x1F00;

    private static readonly object s_gate = new();
    private static bool s_initialized;
    private static nint s_library;

    private static delegate* unmanaged<uint, void> _glEnable;
    private static delegate* unmanaged<uint, void> _glDisable;
    private static delegate* unmanaged<float, float, float, float, void> _glClearColor;
    private static delegate* unmanaged<uint, void> _glClear;
    private static delegate* unmanaged<uint, void> _glDepthFunc;
    private static delegate* unmanaged<byte, void> _glDepthMask;
    private static delegate* unmanaged<uint, void> _glCullFace;
    private static delegate* unmanaged<uint, void> _glFrontFace;
    private static delegate* unmanaged<uint, uint, uint, uint, void> _glBlendFuncSeparate;
    private static delegate* unmanaged<byte, byte, byte, byte, void> _glColorMask;
    private static delegate* unmanaged<int, int, int, int, void> _glViewport;
    private static delegate* unmanaged<int, int, int, int, void> _glScissor;
    private static delegate* unmanaged<uint, nint> _glGetString;
    private static delegate* unmanaged<uint, int*, void> _glGetIntegerv;
    private static delegate* unmanaged<void> _glFinish;
    private static delegate* unmanaged<void> _glFlush;
#if DEBUG
    private static delegate* unmanaged<uint> _glGetError;
    private static bool s_errorChecksEnabled = true;
#endif

    private static delegate* unmanaged<uint, uint> _glCreateShader;
    private static delegate* unmanaged<uint, int, byte**, int*, void> _glShaderSource;
    private static delegate* unmanaged<uint, void> _glCompileShader;
    private static delegate* unmanaged<uint, uint, int*, void> _glGetShaderiv;
    private static delegate* unmanaged<uint, int, int*, byte*, void> _glGetShaderInfoLog;
    private static delegate* unmanaged<uint> _glCreateProgram;
    private static delegate* unmanaged<uint, uint, void> _glAttachShader;
    private static delegate* unmanaged<uint, uint, byte*, void> _glBindAttribLocation;
    private static delegate* unmanaged<uint, void> _glLinkProgram;
    private static delegate* unmanaged<uint, uint, int*, void> _glGetProgramiv;
    private static delegate* unmanaged<uint, int, int*, byte*, void> _glGetProgramInfoLog;
    private static delegate* unmanaged<uint, void> _glUseProgram;
    private static delegate* unmanaged<uint, void> _glDeleteShader;
    private static delegate* unmanaged<uint, void> _glDeleteProgram;
    private static delegate* unmanaged<uint, byte*, int> _glGetUniformLocation;
    private static delegate* unmanaged<int, int, void> _glUniform1i;
    private static delegate* unmanaged<int, float, void> _glUniform1f;
    private static delegate* unmanaged<int, float, float, float, void> _glUniform3f;
    private static delegate* unmanaged<int, int, byte, float*, void> _glUniformMatrix4fv;

    private static delegate* unmanaged<int, uint*, void> _glGenBuffers;
    private static delegate* unmanaged<uint, uint, void> _glBindBuffer;
    private static delegate* unmanaged<uint, nint, void*, uint, void> _glBufferData;
    private static delegate* unmanaged<int, uint*, void> _glDeleteBuffers;
    private static delegate* unmanaged<int, uint*, void> _glGenVertexArrays;
    private static delegate* unmanaged<uint, void> _glBindVertexArray;
    private static delegate* unmanaged<int, uint*, void> _glDeleteVertexArrays;
    private static delegate* unmanaged<uint, void> _glEnableVertexAttribArray;
    private static delegate* unmanaged<uint, void> _glDisableVertexAttribArray;
    private static delegate* unmanaged<uint, int, uint, byte, int, void*, void> _glVertexAttribPointer;
    private static delegate* unmanaged<uint, int, uint, void*, void> _glDrawElements;
    private static delegate* unmanaged<uint, int, int, void> _glDrawArrays;

    private static delegate* unmanaged<int, uint*, void> _glGenRenderbuffers;
    private static delegate* unmanaged<uint, uint, void> _glBindRenderbuffer;
    private static delegate* unmanaged<uint, uint, int, int, void> _glRenderbufferStorage;
    private static delegate* unmanaged<uint, uint, uint, uint, void> _glFramebufferRenderbuffer;
    private static delegate* unmanaged<int, uint*, void> _glDeleteRenderbuffers;
    private static delegate* unmanaged<uint, uint, void> _glBindFramebuffer;
    private static delegate* unmanaged<uint, uint> _glCheckFramebufferStatus;
    private static delegate* unmanaged<uint, void> _glActiveTexture;
    private static delegate* unmanaged<uint, uint, void> _glBindTexture;
    private static delegate* unmanaged<int, uint*, void> _glGenTextures;
    private static delegate* unmanaged<int, uint*, void> _glDeleteTextures;
    private static delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void> _glTexImage2D;
    private static delegate* unmanaged<uint, uint, int, void> _glTexParameteri;
    private static delegate* unmanaged<int, uint*, void> _glGenFramebuffers;
    private static delegate* unmanaged<int, uint*, void> _glDeleteFramebuffers;
    private static delegate* unmanaged<uint, uint, uint, uint, int, void> _glFramebufferTexture2D;
    private static delegate* unmanaged<int, int, int, int, uint, uint, void*, void> _glReadPixels;
    private static delegate* unmanaged<uint, int, void> _glPixelStorei;

    public static bool IsInitialized => s_initialized;

    public static bool SupportsVertexArrays => _glGenVertexArrays != null && _glBindVertexArray != null;

#if DEBUG
    /// <summary>Gets or sets whether DEBUG builds query <c>glGetError</c> at key checkpoints.</summary>
    public static bool ErrorChecksEnabled
    {
        get => s_errorChecksEnabled;
        set => s_errorChecksEnabled = value;
    }

    /// <summary>Returns and clears the last OpenGL error (DEBUG only; Release always returns zero).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetError()
    {
        if (!s_errorChecksEnabled || _glGetError == null)
        {
            return GL_NO_ERROR;
        }

        // Drain queued errors and return the last non-zero one so a stale error is not reported
        // again at the next checkpoint.
        uint error = GL_NO_ERROR;
        while (true)
        {
            uint next = _glGetError();
            if (next == GL_NO_ERROR)
            {
                return error;
            }

            error = next;
        }
    }

    /// <summary>
    /// Checks <c>glGetError</c> at a key checkpoint and returns a diagnostic message when an error is
    /// pending, otherwise null. DEBUG only; Release builds compile this to a constant null.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string? CheckError(string stage)
    {
        uint error = GetError();
        if (error == GL_NO_ERROR)
        {
            return null;
        }

        string message = $"OpenGL error {DescribeError(error)} during {stage}.";
        Debug.WriteLine("[Mew3D] " + message);
        return message;
    }

    private static string DescribeError(uint error) => error switch
    {
        0x0500 => "GL_INVALID_ENUM (0x0500)",
        0x0501 => "GL_INVALID_VALUE (0x0501)",
        0x0502 => "GL_INVALID_OPERATION (0x0502)",
        0x0503 => "GL_STACK_OVERFLOW (0x0503)",
        0x0504 => "GL_STACK_UNDERFLOW (0x0504)",
        0x0505 => "GL_OUT_OF_MEMORY (0x0505)",
        0x0506 => "GL_INVALID_FRAMEBUFFER_OPERATION (0x0506)",
        _ => $"0x{error:X4}",
    };
#else
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetError() => GL_NO_ERROR;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string? CheckError(string stage) => null;
#endif

    public static void EnsureInitialized()
    {
        if (s_initialized)
        {
            return;
        }

        lock (s_gate)
        {
            if (s_initialized)
            {
                return;
            }

            LoadLibrary();
            LoadFunctions();

            if (_glEnable == null || _glClear == null || _glCreateShader == null || _glCreateProgram == null ||
                _glGenBuffers == null || _glBufferData == null || _glDrawElements == null ||
                _glGenRenderbuffers == null || _glBindFramebuffer == null ||
                _glGenTextures == null || _glGenFramebuffers == null || _glFramebufferTexture2D == null)
            {
                throw new PlatformNotSupportedException("The OpenGL entry points required by Mew3D are unavailable.");
            }

            s_initialized = true;
        }
    }

    private static void LoadLibrary()
    {
        string[] candidates = OperatingSystem.IsWindows()
            ? ["opengl32.dll"]
            : ["libGL.so.1", "libGL.so", "libOpenGL.so.0"];

        foreach (string candidate in candidates)
        {
            if (NativeLibrary.TryLoad(candidate, out s_library))
            {
                return;
            }
        }
    }

    private static void LoadFunctions()
    {
        _glEnable = (delegate* unmanaged<uint, void>)GetProc("glEnable");
        _glDisable = (delegate* unmanaged<uint, void>)GetProc("glDisable");
        _glClearColor = (delegate* unmanaged<float, float, float, float, void>)GetProc("glClearColor");
        _glClear = (delegate* unmanaged<uint, void>)GetProc("glClear");
        _glDepthFunc = (delegate* unmanaged<uint, void>)GetProc("glDepthFunc");
        _glDepthMask = (delegate* unmanaged<byte, void>)GetProc("glDepthMask");
        _glCullFace = (delegate* unmanaged<uint, void>)GetProc("glCullFace");
        _glFrontFace = (delegate* unmanaged<uint, void>)GetProc("glFrontFace");
        _glBlendFuncSeparate = (delegate* unmanaged<uint, uint, uint, uint, void>)GetProc("glBlendFuncSeparate");
        _glColorMask = (delegate* unmanaged<byte, byte, byte, byte, void>)GetProc("glColorMask");
        _glViewport = (delegate* unmanaged<int, int, int, int, void>)GetProc("glViewport");
        _glScissor = (delegate* unmanaged<int, int, int, int, void>)GetProc("glScissor");
        _glGetString = (delegate* unmanaged<uint, nint>)GetProc("glGetString");
        _glGetIntegerv = (delegate* unmanaged<uint, int*, void>)GetProc("glGetIntegerv");
        _glFinish = (delegate* unmanaged<void>)GetProc("glFinish");
        _glFlush = (delegate* unmanaged<void>)GetProc("glFlush");
#if DEBUG
        _glGetError = (delegate* unmanaged<uint>)GetProc("glGetError");
#endif

        _glCreateShader = (delegate* unmanaged<uint, uint>)GetProc("glCreateShader");
        _glShaderSource = (delegate* unmanaged<uint, int, byte**, int*, void>)GetProc("glShaderSource");
        _glCompileShader = (delegate* unmanaged<uint, void>)GetProc("glCompileShader");
        _glGetShaderiv = (delegate* unmanaged<uint, uint, int*, void>)GetProc("glGetShaderiv");
        _glGetShaderInfoLog = (delegate* unmanaged<uint, int, int*, byte*, void>)GetProc("glGetShaderInfoLog");
        _glCreateProgram = (delegate* unmanaged<uint>)GetProc("glCreateProgram");
        _glAttachShader = (delegate* unmanaged<uint, uint, void>)GetProc("glAttachShader");
        _glBindAttribLocation = (delegate* unmanaged<uint, uint, byte*, void>)GetProc("glBindAttribLocation");
        _glLinkProgram = (delegate* unmanaged<uint, void>)GetProc("glLinkProgram");
        _glGetProgramiv = (delegate* unmanaged<uint, uint, int*, void>)GetProc("glGetProgramiv");
        _glGetProgramInfoLog = (delegate* unmanaged<uint, int, int*, byte*, void>)GetProc("glGetProgramInfoLog");
        _glUseProgram = (delegate* unmanaged<uint, void>)GetProc("glUseProgram");
        _glDeleteShader = (delegate* unmanaged<uint, void>)GetProc("glDeleteShader");
        _glDeleteProgram = (delegate* unmanaged<uint, void>)GetProc("glDeleteProgram");
        _glGetUniformLocation = (delegate* unmanaged<uint, byte*, int>)GetProc("glGetUniformLocation");
        _glUniform1i = (delegate* unmanaged<int, int, void>)GetProc("glUniform1i");
        _glUniform1f = (delegate* unmanaged<int, float, void>)GetProc("glUniform1f");
        _glUniform3f = (delegate* unmanaged<int, float, float, float, void>)GetProc("glUniform3f");
        _glUniformMatrix4fv = (delegate* unmanaged<int, int, byte, float*, void>)GetProc("glUniformMatrix4fv");

        _glGenBuffers = (delegate* unmanaged<int, uint*, void>)GetProc("glGenBuffers");
        _glBindBuffer = (delegate* unmanaged<uint, uint, void>)GetProc("glBindBuffer");
        _glBufferData = (delegate* unmanaged<uint, nint, void*, uint, void>)GetProc("glBufferData");
        _glDeleteBuffers = (delegate* unmanaged<int, uint*, void>)GetProc("glDeleteBuffers");
        _glGenVertexArrays = (delegate* unmanaged<int, uint*, void>)GetProc("glGenVertexArrays");
        _glBindVertexArray = (delegate* unmanaged<uint, void>)GetProc("glBindVertexArray");
        _glDeleteVertexArrays = (delegate* unmanaged<int, uint*, void>)GetProc("glDeleteVertexArrays");
        _glEnableVertexAttribArray = (delegate* unmanaged<uint, void>)GetProc("glEnableVertexAttribArray");
        _glDisableVertexAttribArray = (delegate* unmanaged<uint, void>)GetProc("glDisableVertexAttribArray");
        _glVertexAttribPointer = (delegate* unmanaged<uint, int, uint, byte, int, void*, void>)GetProc("glVertexAttribPointer");
        _glDrawElements = (delegate* unmanaged<uint, int, uint, void*, void>)GetProc("glDrawElements");
        _glDrawArrays = (delegate* unmanaged<uint, int, int, void>)GetProc("glDrawArrays");

        _glGenRenderbuffers = (delegate* unmanaged<int, uint*, void>)GetProc("glGenRenderbuffers");
        _glBindRenderbuffer = (delegate* unmanaged<uint, uint, void>)GetProc("glBindRenderbuffer");
        _glRenderbufferStorage = (delegate* unmanaged<uint, uint, int, int, void>)GetProc("glRenderbufferStorage");
        _glFramebufferRenderbuffer = (delegate* unmanaged<uint, uint, uint, uint, void>)GetProc("glFramebufferRenderbuffer");
        _glDeleteRenderbuffers = (delegate* unmanaged<int, uint*, void>)GetProc("glDeleteRenderbuffers");
        _glBindFramebuffer = (delegate* unmanaged<uint, uint, void>)GetProc("glBindFramebuffer");
        _glCheckFramebufferStatus = (delegate* unmanaged<uint, uint>)GetProc("glCheckFramebufferStatus");
        _glActiveTexture = (delegate* unmanaged<uint, void>)GetProc("glActiveTexture");
        _glBindTexture = (delegate* unmanaged<uint, uint, void>)GetProc("glBindTexture");
        _glGenTextures = (delegate* unmanaged<int, uint*, void>)GetProc("glGenTextures");
        _glDeleteTextures = (delegate* unmanaged<int, uint*, void>)GetProc("glDeleteTextures");
        _glTexImage2D = (delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)GetProc("glTexImage2D");
        _glTexParameteri = (delegate* unmanaged<uint, uint, int, void>)GetProc("glTexParameteri");
        _glGenFramebuffers = (delegate* unmanaged<int, uint*, void>)GetProc("glGenFramebuffers");
        _glDeleteFramebuffers = (delegate* unmanaged<int, uint*, void>)GetProc("glDeleteFramebuffers");
        _glFramebufferTexture2D = (delegate* unmanaged<uint, uint, uint, uint, int, void>)GetProc("glFramebufferTexture2D");
        _glReadPixels = (delegate* unmanaged<int, int, int, int, uint, uint, void*, void>)GetProc("glReadPixels");
        _glPixelStorei = (delegate* unmanaged<uint, int, void>)GetProc("glPixelStorei");
    }

    private static nint GetProc(string name)
    {
        nint proc = 0;
        if (OperatingSystem.IsWindows())
        {
            proc = WglGetProcAddress(name);
        }
        else if (OperatingSystem.IsLinux())
        {
            // MewUI.X11 uses GLX for windows, but its surfaceless headless mode uses an EGL
            // context. Try both loaders so the same control works on either.
            try
            {
                proc = GlxGetProcAddress(name);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
            }

            if (IsInvalidProc(proc))
            {
                try
                {
                    proc = EglGetProcAddress(name);
                }
                catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
                {
                }
            }
        }

        if (IsInvalidProc(proc) && s_library != 0)
        {
            NativeLibrary.TryGetExport(s_library, name, out proc);
        }

        return IsInvalidProc(proc) ? 0 : proc;
    }

    private static bool IsInvalidProc(nint proc)
        => proc == 0 || proc == 1 || proc == 2 || proc == 3 || proc == -1;

    public static void Enable(uint capability) => _glEnable(capability);
    public static void Disable(uint capability) => _glDisable(capability);
    public static void ClearColor(float r, float g, float b, float a) => _glClearColor(r, g, b, a);
    public static void Clear(uint mask) => _glClear(mask);
    public static void DepthFunc(uint function) => _glDepthFunc(function);
    public static void DepthMask(bool enabled) => _glDepthMask((byte)(enabled ? 1 : 0));
    public static void CullFace(uint face) => _glCullFace(face);
    public static void FrontFace(uint mode) => _glFrontFace(mode);
    public static void BlendFuncSeparate(uint srcRgb, uint dstRgb, uint srcAlpha, uint dstAlpha)
        => _glBlendFuncSeparate(srcRgb, dstRgb, srcAlpha, dstAlpha);
    public static void ColorMask(bool r, bool g, bool b, bool a)
        => _glColorMask((byte)(r ? 1 : 0), (byte)(g ? 1 : 0), (byte)(b ? 1 : 0), (byte)(a ? 1 : 0));
    public static void Viewport(int x, int y, int width, int height) => _glViewport(x, y, width, height);
    public static void Scissor(int x, int y, int width, int height) => _glScissor(x, y, width, height);
    public static void Finish() => _glFinish();
    public static void Flush() => _glFlush();
    public static void ActiveTexture(uint texture) => _glActiveTexture(texture);
    public static void BindTexture(uint target, uint texture) => _glBindTexture(target, texture);

    public static void GenTexture(out uint texture)
    {
        uint value = 0;
        _glGenTextures(1, &value);
        texture = value;
    }

    public static void DeleteTexture(uint texture) => _glDeleteTextures(1, &texture);
    public static void TexImage2D(uint target, int level, int internalFormat, int width, int height,
        int border, uint format, uint type, nint pixels)
        => _glTexImage2D(target, level, internalFormat, width, height, border, format, type, (void*)pixels);
    public static void TexParameteri(uint target, uint parameter, int value) => _glTexParameteri(target, parameter, value);

    public static void GenFramebuffer(out uint framebuffer)
    {
        uint value = 0;
        _glGenFramebuffers(1, &value);
        framebuffer = value;
    }

    public static void DeleteFramebuffer(uint framebuffer) => _glDeleteFramebuffers(1, &framebuffer);

    public static void FramebufferTexture2D(uint target, uint attachment, uint textureTarget, uint texture, int level)
        => _glFramebufferTexture2D(target, attachment, textureTarget, texture, level);

    public static void ReadPixels(int x, int y, int width, int height, uint format, uint type, nint pixels)
        => _glReadPixels(x, y, width, height, format, type, (void*)pixels);

    public static void PixelStorei(uint parameter, int value) => _glPixelStorei(parameter, value);

    public static string? GetString(uint name)
    {
        nint pointer = _glGetString(name);
        return pointer == 0 ? null : Marshal.PtrToStringAnsi(pointer);
    }

    public static int GetInteger(uint name)
    {
        int value = 0;
        _glGetIntegerv(name, &value);
        return value;
    }

    public static uint CreateShader(uint type) => _glCreateShader(type);

    public static void ShaderSource(uint shader, string source)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(source);
        fixed (byte* bytesPointer = bytes)
        {
            byte* text = bytesPointer;
            int length = bytes.Length;
            _glShaderSource(shader, 1, &text, &length);
        }
    }

    public static void CompileShader(uint shader) => _glCompileShader(shader);
    public static int GetShader(uint shader, uint parameter)
    {
        int value = 0;
        _glGetShaderiv(shader, parameter, &value);
        return value;
    }

    public static string GetShaderInfoLog(uint shader)
    {
        int length = GetShader(shader, GL_INFO_LOG_LENGTH);
        if (length <= 1)
        {
            return string.Empty;
        }

        var buffer = new byte[length];
        int written;
        fixed (byte* pointer = buffer)
        {
            _glGetShaderInfoLog(shader, length, &written, pointer);
        }

        return Encoding.UTF8.GetString(buffer, 0, Math.Max(0, written));
    }

    public static uint CreateProgram() => _glCreateProgram();
    public static void AttachShader(uint program, uint shader) => _glAttachShader(program, shader);
    public static void LinkProgram(uint program) => _glLinkProgram(program);
    public static void UseProgram(uint program) => _glUseProgram(program);
    public static void DeleteShader(uint shader) => _glDeleteShader(shader);
    public static void DeleteProgram(uint program) => _glDeleteProgram(program);

    public static void BindAttribLocation(uint program, uint index, string name)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(name + "\0");
        fixed (byte* pointer = bytes)
        {
            _glBindAttribLocation(program, index, pointer);
        }
    }

    public static int GetProgram(uint program, uint parameter)
    {
        int value = 0;
        _glGetProgramiv(program, parameter, &value);
        return value;
    }

    public static string GetProgramInfoLog(uint program)
    {
        int length = GetProgram(program, GL_INFO_LOG_LENGTH);
        if (length <= 1)
        {
            return string.Empty;
        }

        var buffer = new byte[length];
        int written;
        fixed (byte* pointer = buffer)
        {
            _glGetProgramInfoLog(program, length, &written, pointer);
        }

        return Encoding.UTF8.GetString(buffer, 0, Math.Max(0, written));
    }

    public static int GetUniformLocation(uint program, string name)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(name + "\0");
        fixed (byte* pointer = bytes)
        {
            return _glGetUniformLocation(program, pointer);
        }
    }

    public static void Uniform1i(int location, int value) => _glUniform1i(location, value);
    public static void Uniform1f(int location, float value) => _glUniform1f(location, value);
    public static void Uniform3f(int location, float x, float y, float z) => _glUniform3f(location, x, y, z);
    public static void UniformMatrix4f(int location, in System.Numerics.Matrix4x4 matrix)
    {
        System.Numerics.Matrix4x4 copy = matrix;
        _glUniformMatrix4fv(location, 1, 0, &copy.M11);
    }

    public static void GenBuffers(int count, out uint buffer)
    {
        uint value = 0;
        _glGenBuffers(count, &value);
        buffer = value;
    }

    public static void BindBuffer(uint target, uint buffer) => _glBindBuffer(target, buffer);
    public static void BufferData(uint target, nint size, void* data, uint usage) => _glBufferData(target, size, data, usage);
    public static void DeleteBuffer(uint buffer) => _glDeleteBuffers(1, &buffer);

    public static void GenVertexArray(out uint array)
    {
        uint value = 0;
        if (_glGenVertexArrays != null)
        {
            _glGenVertexArrays(1, &value);
        }

        array = value;
    }

    public static void BindVertexArray(uint array)
    {
        if (_glBindVertexArray != null)
        {
            _glBindVertexArray(array);
        }
    }

    public static void DeleteVertexArray(uint array)
    {
        if (_glDeleteVertexArrays != null)
        {
            _glDeleteVertexArrays(1, &array);
        }
    }

    public static void EnableVertexAttribArray(uint index) => _glEnableVertexAttribArray(index);
    public static void DisableVertexAttribArray(uint index)
    {
        if (_glDisableVertexAttribArray != null)
        {
            _glDisableVertexAttribArray(index);
        }
    }

    public static void VertexAttribPointer(uint index, int size, uint type, bool normalized, int stride, nint offset)
        => _glVertexAttribPointer(index, size, type, (byte)(normalized ? 1 : 0), stride, (void*)offset);

    public static void DrawElements(uint mode, int count, uint type, nint offset)
        => _glDrawElements(mode, count, type, (void*)offset);

    public static void DrawArrays(uint mode, int first, int count)
    {
        if (_glDrawArrays != null)
        {
            _glDrawArrays(mode, first, count);
        }
    }

    public static void GenRenderbuffer(out uint renderbuffer)
    {
        uint value = 0;
        _glGenRenderbuffers(1, &value);
        renderbuffer = value;
    }

    public static void BindRenderbuffer(uint target, uint renderbuffer) => _glBindRenderbuffer(target, renderbuffer);
    public static void RenderbufferStorage(uint target, uint format, int width, int height)
        => _glRenderbufferStorage(target, format, width, height);
    public static void FramebufferRenderbuffer(uint target, uint attachment, uint renderbufferTarget, uint renderbuffer)
        => _glFramebufferRenderbuffer(target, attachment, renderbufferTarget, renderbuffer);
    public static void DeleteRenderbuffer(uint renderbuffer) => _glDeleteRenderbuffers(1, &renderbuffer);
    public static void BindFramebuffer(uint target, uint framebuffer) => _glBindFramebuffer(target, framebuffer);
    public static uint CheckFramebufferStatus(uint target) => _glCheckFramebufferStatus(target);

    public static void RestoreMewVGState()
    {
        UseProgram(0);
        BindVertexArray(0);
        BindBuffer(GL_ARRAY_BUFFER, 0);
        BindBuffer(GL_ELEMENT_ARRAY_BUFFER, 0);
        DisableVertexAttribArray(0);
        DisableVertexAttribArray(1);
        DisableVertexAttribArray(2);
        Disable(GL_DEPTH_TEST);
        Disable(GL_CULL_FACE);
        Disable(GL_SCISSOR_TEST);
        FrontFace(GL_CCW);
        DepthMask(true);
        ColorMask(true, true, true, true);
        ActiveTexture(GL_TEXTURE0);
        BindTexture(GL_TEXTURE_2D, 0);
        Enable(GL_BLEND);
        BlendFuncSeparate(GL_ONE, GL_ONE_MINUS_SRC_ALPHA, GL_ONE, GL_ONE_MINUS_SRC_ALPHA);
    }

    [DllImport("opengl32.dll", EntryPoint = "wglGetProcAddress", CharSet = CharSet.Ansi)]
    private static extern nint WglGetProcAddress(string name);

    [DllImport("libGL.so.1", EntryPoint = "glXGetProcAddress", CharSet = CharSet.Ansi)]
    private static extern nint GlxGetProcAddress(string name);

    [DllImport("libEGL.so.1", EntryPoint = "eglGetProcAddress", CharSet = CharSet.Ansi)]
    private static extern nint EglGetProcAddress(string name);
}
