using System.Diagnostics;
using System.Numerics;
using System.Runtime.Versioning;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Layeron.Mew3D;

/// <summary>
/// Cross-platform GPU 3D control for MewUI. On MewVG desktop GL backends it renders directly into a
/// backend-owned texture and is sampled with no per-frame readback. On Windows it can also use the
/// optional Direct2D and GDI hosts registered through <see cref="Mew3DInterop"/>.
/// </summary>
/// <remarks>
/// There is intentionally no CPU fallback. If the active backend has no usable 3D host, the control
/// draws nothing and exposes the reason through <see cref="PathDescription"/> and
/// <see cref="LastError"/> instead of silently switching to a slow path.
/// </remarks>
[UnsupportedOSPlatform("macos", "Mew3D has no macOS 3D surface host yet.")]
public sealed class Mew3DView : FrameworkElement
{
    private const double DefaultWidth = 320;
    private const double DefaultHeight = 240;
    private const double OrbitDegreesPerPixel = 0.4;
    private const double WheelZoomExponent = 0.12;
    private const double MaxFrameDeltaSeconds = 1.0;

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _lastFrameTime;

    private IGraphicsFactory? _factory;
    private IMew3DSurfaceHost? _gpuHost;
    private bool _gpuResolved;
    private bool _gpuUnavailable;
    private IGpuInteropInvalidationSource? _invalidationSource;

    private bool _dragging;
    private Point _lastPointer;
    private bool _orbitInitialized;

    /// <summary>Creates a view with an empty scene.</summary>
    public Mew3DView()
    {
        Scene = new Scene();
    }

    private Scene _scene = null!;
    private bool _continuousAnimation = true;

    /// <summary>Gets or sets the scene. The instance is mutated in place; assigning a new scene invalidates the view.</summary>
    public Scene Scene
    {
        get => _scene;
        set
        {
            _scene = value ?? throw new ArgumentNullException(nameof(value));
            _orbitInitialized = false;
            InvalidateVisual();
        }
    }

    /// <summary>Gets or sets whether the control requests another frame after each successful render; the default is true.</summary>
    public bool ContinuousAnimation
    {
        get => _continuousAnimation;
        set
        {
            if (_continuousAnimation == value)
            {
                return;
            }

            _continuousAnimation = value;
            if (value)
            {
                InvalidateVisual();
            }
        }
    }

    /// <summary>Gets or sets whether dragging with the left button orbits the camera and the wheel zooms; the default is true.</summary>
    public bool EnableOrbitControls { get; set; } = true;

    /// <summary>
    /// Occurs at the start of each rendered frame. <c>deltaSeconds</c> is the wall-clock time since
    /// the previous render, suitable for animating the scene in place.
    /// </summary>
    public event Action<Mew3DView, double>? UpdateScene;

    /// <summary>Gets the description of the active path, for diagnostics overlays.</summary>
    public string PathDescription { get; private set; } = "Pending";

    /// <summary>Gets the last GPU-host error or unavailability reason, or null when the GPU path is healthy.</summary>
    public string? LastError { get; private set; }

    /// <summary>Gets the last frame time in milliseconds.</summary>
    public double LastFrameMilliseconds { get; private set; }

    /// <summary>
    /// Clears a <c>GPU unavailable</c> state and tries to create the surface host again on the next
    /// render. Call this after registering a host or after a driver/remote-desktop change.
    /// </summary>
    public void ResetGpuPath()
    {
        ResetGpuState();
        InvalidateVisual();
    }

    /// <summary>Gets the framebuffer width in device pixels.</summary>
    public int PixelWidth { get; private set; }

    /// <summary>Gets the framebuffer height in device pixels.</summary>
    public int PixelHeight { get; private set; }

    /// <summary>Measures as the available area, or a 320x240 default when no finite size is offered.</summary>
    protected override Size MeasureContent(Size availableSize)
    {
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : DefaultWidth;
        double height = double.IsFinite(availableSize.Height) ? availableSize.Height : DefaultHeight;
        return new Size(Math.Max(1, width), Math.Max(1, height));
    }

    protected override void OnRender(IGraphicsContext context)
    {
        base.OnRender(context);

        double dpiScale = context.DpiScale > 0 ? context.DpiScale : 1.0;
        int pixelWidth = Math.Max(1, (int)Math.Ceiling(Bounds.Width * dpiScale));
        int pixelHeight = Math.Max(1, (int)Math.Ceiling(Bounds.Height * dpiScale));

        UpdateSceneAnimation();
        long started = Stopwatch.GetTimestamp();
        bool rendered = TryRenderGpu(context, pixelWidth, pixelHeight);
        LastFrameMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        // A backend without a 3D host has nothing to animate. Do not spin the render loop; call
        // ResetGpuPath() (or attach the control to a different window) to retry host creation.
        if (ContinuousAnimation && rendered)
        {
            InvalidateVisual();
        }
    }

    private void UpdateSceneAnimation()
    {
        double now = _clock.Elapsed.TotalSeconds;
        double delta = _lastFrameTime <= 0 ? 0 : now - _lastFrameTime;
        _lastFrameTime = now;

        if (delta < 0 || delta > MaxFrameDeltaSeconds)
        {
            delta = 0;
        }

        UpdateScene?.Invoke(this, delta);
    }

    private bool TryRenderGpu(IGraphicsContext context, int pixelWidth, int pixelHeight)
    {
        if (_gpuUnavailable)
        {
            return false;
        }

        if (!_gpuResolved)
        {
            _gpuResolved = true;
            _factory = GetGraphicsFactory();

            if (Mew3DInterop.TryResolve(_factory.Backend, out IMew3DSurfaceHostProvider provider))
            {
                _gpuHost = provider.TryCreateHost(_factory);
            }

            if (_gpuHost is null && Gl3DHost.IsSupportedBackend(_factory))
            {
                _gpuHost = new Gl3DHost(_factory);
            }

            if (_gpuHost is null)
            {
                MarkUnavailable($"Backend '{_factory.Backend}' has no registered 3D surface host.");
                return false;
            }
        }

        try
        {
            if (!_gpuHost!.EnsureSurface(pixelWidth, pixelHeight))
            {
                MarkUnavailable(_gpuHost.LastError ?? "The OpenGL surface could not be created.");
                return false;
            }

            IImage? image = _gpuHost.Paint(Scene, pixelWidth, pixelHeight);
            if (image is null && _gpuHost.SurfaceInvalidated && _factory is not null)
            {
                _gpuHost.Dispose();
                _gpuHost = Mew3DInterop.TryResolve(_factory.Backend, out IMew3DSurfaceHostProvider provider)
                    ? provider.TryCreateHost(_factory)
                    : Gl3DHost.IsSupportedBackend(_factory) ? new Gl3DHost(_factory) : null;

                if (_gpuHost is not null && _gpuHost.EnsureSurface(pixelWidth, pixelHeight))
                {
                    image = _gpuHost.Paint(Scene, pixelWidth, pixelHeight);
                }
            }

            if (image is null)
            {
                MarkUnavailable(_gpuHost?.LastError ?? "The 3D surface host produced no image.");
                return false;
            }

            PixelWidth = pixelWidth;
            PixelHeight = pixelHeight;
            PathDescription = _gpuHost!.Description;
            LastError = _gpuHost.LastError;
            context.DrawImage(image, Bounds);
            return true;
        }
        catch (Exception ex)
        {
            MarkUnavailable(ex.Message);
            return false;
        }
    }

    private void MarkUnavailable(string reason)
    {
        _gpuUnavailable = true;
        LastError = reason;
        PathDescription = $"GPU unavailable: {reason}";
        _gpuHost?.Dispose();
        _gpuHost = null;
        Debug.WriteLine($"[Mew3DView] GPU path unavailable: {reason}");
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (!EnableOrbitControls || e.Handled || e.Button != MouseButton.Left)
        {
            return;
        }

        EnsureOrbitInitialized();
        _dragging = true;
        _lastPointer = e.GetPosition(this);
        e.Handled = true;
        (FindVisualRoot() as Window)?.CaptureMouse(this);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (!_dragging || !e.LeftButton)
        {
            return;
        }

        Point position = e.GetPosition(this);
        double dx = position.X - _lastPointer.X;
        double dy = position.Y - _lastPointer.Y;
        _lastPointer = position;

        Camera camera = Scene.Camera;
        camera.OrbitYaw -= (float)(dx * OrbitDegreesPerPixel);
        camera.OrbitPitch = Math.Clamp(camera.OrbitPitch + (float)(dy * OrbitDegreesPerPixel), -89f, 89f);
        camera.ApplyOrbit();
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        (FindVisualRoot() as Window)?.ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);

        if (!EnableOrbitControls || e.Handled)
        {
            return;
        }

        EnsureOrbitInitialized();
        Camera camera = Scene.Camera;
        float factor = MathF.Exp((float)(-e.Delta.Y * WheelZoomExponent));
        camera.Zoom(factor);
        e.Handled = true;
        InvalidateVisual();
    }

    private void EnsureOrbitInitialized()
    {
        if (_orbitInitialized)
        {
            return;
        }

        _orbitInitialized = true;

        Camera camera = Scene.Camera;
        Vector3 offset = camera.Position - camera.OrbitTarget;
        float distance = offset.Length();
        if (distance < 1e-4f)
        {
            return;
        }

        camera.OrbitDistance = distance;
        camera.OrbitYaw = MathF.Atan2(offset.X, offset.Z) * (180f / MathF.PI);
        camera.OrbitPitch = MathF.Asin(Math.Clamp(offset.Y / distance, -1f, 1f)) * (180f / MathF.PI);
    }

    protected override void OnVisualRootChanged(Element? oldRoot, Element? newRoot)
    {
        base.OnVisualRootChanged(oldRoot, newRoot);
        UnsubscribeInvalidation();

        if (newRoot is Window window && window.GraphicsFactory is IGpuInteropInvalidationSource source)
        {
            _invalidationSource = source;
            source.GpuInteropInvalidated += OnGpuInteropInvalidated;
        }

        // A different window may use a different factory/context.
        ResetGpuState();
    }

    private void UnsubscribeInvalidation()
    {
        if (_invalidationSource is null)
        {
            return;
        }

        _invalidationSource.GpuInteropInvalidated -= OnGpuInteropInvalidated;
        _invalidationSource = null;
    }

    private void OnGpuInteropInvalidated(object? sender, GpuInteropInvalidatedEventArgs e)
    {
        var dispatcher = Application.IsRunning ? Application.Current.Dispatcher : null;
        if (dispatcher is not null && !dispatcher.IsOnUIThread)
        {
            dispatcher.BeginInvoke(() => OnGpuInteropInvalidated(sender, e));
            return;
        }

        ResetGpuState();
        InvalidateVisual();
    }

    private void ResetGpuState()
    {
        _gpuHost?.Dispose();
        _gpuHost = null;
        _gpuResolved = false;
        _gpuUnavailable = false;
        PathDescription = "Pending";
        LastError = null;
    }

    protected override void OnDispose()
    {
        UnsubscribeInvalidation();
        _gpuHost?.Dispose();
        _gpuHost = null;
        base.OnDispose();
    }
}
