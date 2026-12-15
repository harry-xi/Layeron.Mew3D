using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Headless;

using Layeron.Mew3D;
using Layeron.Mew3D.Sample;
using Layeron.Mew3D.Windows;

int width = ReadInt("--width", 900);
int height = ReadInt("--height", 600);
string output = ReadValue("--out", "capture.ppm");
string backend = ReadValue("--backend", "auto");

Register(backend);

using var session = HeadlessSession.Start(new HeadlessOptions
{
    Rendering = HeadlessRendering.Offscreen,
    Dpi = 96,
    Clock = HeadlessClock.Virtual,
});

var demo = session.Run(() =>
{
    var created = new DemoScene { Animate = false };
    created.View.ContinuousAnimation = false;

    var window = new Window
    {
        WindowSize = WindowSize.Fixed(width, height),
        Content = created.View,
    };
    window.Show();
    return created;
});

session.RunJobs();
HeadlessFrame frame = session.Run(() => demo.View.FindVisualRoot() is Window window
    ? window.CaptureFrame()
    : throw new InvalidOperationException("The view is not attached to a window."));

if (Environment.GetCommandLineArgs().Contains("--resize", StringComparer.OrdinalIgnoreCase))
{
    int resizedWidth = width + 64;
    int resizedHeight = height + 32;
    session.Run(() =>
    {
        if (demo.View.FindVisualRoot() is Window window)
        {
            window.WindowSize = WindowSize.Fixed(resizedWidth, resizedHeight);
        }
    });
    session.RunJobs();
    frame = session.Run(() => demo.View.FindVisualRoot() is Window window
        ? window.CaptureFrame()
        : throw new InvalidOperationException("The view is not attached to a window."));
    Console.WriteLine($"resized   : {frame.Width}x{frame.Height}");
}

WritePpm(output, frame);
Console.WriteLine($"backend   : {Application.Current.GraphicsFactory.Backend}");
Console.WriteLine($"path      : {demo.View.PathDescription}");
Console.WriteLine($"error     : {demo.View.LastError ?? "-"}");
Console.WriteLine($"frame     : {demo.View.LastFrameMilliseconds:0.00} ms");
Console.WriteLine($"framebuffer: {demo.View.PixelWidth}x{demo.View.PixelHeight}");
Console.WriteLine($"image     : {frame.Width}x{frame.Height} -> {Path.GetFullPath(output)}");

static string ReadValue(string name, string fallback)
{
    string[] args = Environment.GetCommandLineArgs();
    for (int i = 0; i + 1 < args.Length; i++)
    {
        if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            return args[i + 1];
        }
    }

    return fallback;
}

static int ReadInt(string name, int fallback)
    => int.TryParse(ReadValue(name, fallback.ToString()), out int value) ? value : fallback;

static void Register(string backend)
{
    // HeadlessSession installs its own platform host; only the graphics backend is registered here.
    if (OperatingSystem.IsWindows())
    {
        if (backend.Equals("d2d", StringComparison.OrdinalIgnoreCase))
        {
            Direct2DBackend.Register();
        }
        else if (backend.Equals("gdi", StringComparison.OrdinalIgnoreCase))
        {
            GdiBackend.Register();
        }
        else
        {
            MewVGWin32Backend.Register();
        }

        Windows3DInterop.Register();
    }
    else if (OperatingSystem.IsLinux())
    {
        MewVGX11Backend.Register();
    }
    else
    {
        throw new PlatformNotSupportedException("The capture tool supports Windows and Linux.");
    }
}

static void WritePpm(string path, HeadlessFrame frame)
{
    string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
    if (!string.IsNullOrEmpty(directory))
    {
        Directory.CreateDirectory(directory);
    }

    using var stream = File.Create(path);
    using var writer = new StreamWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true);
    writer.Write($"P6\n{frame.Width} {frame.Height}\n255\n");
    writer.Flush();

    byte[] rgb = new byte[frame.Width * frame.Height * 3];
    ReadOnlySpan<byte> pixels = frame.Pixels;
    for (int y = 0; y < frame.Height; y++)
    {
        int source = y * frame.Stride;
        int destination = y * frame.Width * 3;
        for (int x = 0; x < frame.Width; x++)
        {
            rgb[destination + 0] = pixels[source + 2];
            rgb[destination + 1] = pixels[source + 1];
            rgb[destination + 2] = pixels[source + 0];
            source += 4;
            destination += 3;
        }
    }

    stream.Write(rgb, 0, rgb.Length);
}
