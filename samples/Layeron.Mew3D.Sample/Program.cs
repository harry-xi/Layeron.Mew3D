using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

using Layeron.Mew3D;
using Layeron.Mew3D.Sample;
using Layeron.Mew3D.Windows;

Startup(args);

string? stlPath = ReadValue(args, "--stl");
DemoScene? demo = null;
StlScene? stl = null;

Mew3DView view;
if (stlPath is null)
{
    demo = new DemoScene();
    view = demo.View;
}
else
{
    try
    {
        stl = new StlScene(StlLoader.Load(stlPath));
        view = stl.View;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Failed to load STL '{stlPath}': {ex.Message}");
        return;
    }
}

var statusPath = new TextBlock { Text = "Path: pending", FontSize = 12};
var statusFrame = new TextBlock { Text = "Frame: -", FontSize = 12 };
var statusBackend = new TextBlock { Text = "Backend: -", FontSize = 12 };

var animateCheck = new CheckBox
{
    Content = new TextBlock { Text = "Animate" },
    IsChecked = true,
};

animateCheck.CheckedChanged += value =>
{
    bool animate = value == true;
    if (demo is not null)
    {
        demo.Animate = animate;
    }

    if (stl is not null)
    {
        stl.Animate = animate;
    }

    view.ContinuousAnimation = animate;
    view.InvalidateVisual();
};

var status = new StackPanel
{
    Orientation = Orientation.Vertical,
    Spacing = 3,
    HorizontalAlignment = HorizontalAlignment.Right,
    MaxWidth = 460,
};
status.Add(statusBackend);
status.Add(statusPath);
status.Add(statusFrame);

var title = new TextBlock
{
    Text = "Mew3D",
    FontSize = 21,
    FontWeight = FontWeight.SemiBold,
};
var subtitle = new TextBlock
{
    Text = "Zero-copy GPU 3D control for MewUI - drag to orbit, wheel to zoom, --stl <file> to load a model",
    FontSize = 12,
};

var headings = new StackPanel { Orientation = Orientation.Vertical, Spacing = 2 };
headings.Add(title);
headings.Add(subtitle);

var right = new StackPanel
{
    Orientation = Orientation.Vertical,
    Spacing = 6,
    HorizontalAlignment = HorizontalAlignment.Right,
};
right.Add(animateCheck);
right.Add(status);

var toolbarGrid = new DockPanel { Spacing = 16 };
DockPanel.SetDock(headings, Dock.Left);
DockPanel.SetDock(right, Dock.Right);
toolbarGrid.Add(headings);
toolbarGrid.Add(right);

var toolbar = new Border
{
    Padding = new Thickness(18, 12, 18, 12),
    BorderThickness = 1,
    Child = toolbarGrid,
};

var layout = new DockPanel();
DockPanel.SetDock(toolbar, Dock.Top);
layout.Add(toolbar);
layout.Add(view);

var window = new Window
{
    Title = "Mew3D Sample",
    WindowSize = WindowSize.Resizable(1120, 760, minWidth: 640, minHeight: 420),
    Content = layout,
};

window.Loaded += () =>
{
    statusBackend.Text = $"Backend: {Application.Current.GraphicsFactory.Backend}";
    var settings = Application.Current.RenderLoopSettings;
    settings.TargetFps = 0;
    settings.VSyncEnabled = true;
    settings.Continuous = true;

    var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250));
    timer.Tick += () =>
    {
        statusPath.Text = $"Path: {view.PathDescription}";
        statusFrame.Text = $"Frame: {view.LastFrameMilliseconds:0.00} ms";
    };
    timer.Start();
    window.Closed += timer.Dispose;
};

window.Closed += () =>
{
    if (Application.IsRunning)
    {
        Application.Current.RenderLoopSettings.Continuous = false;
    }
};

Application.Run(window);

static void Startup(string[] args)
{
    if (OperatingSystem.IsWindows())
    {
        Win32Platform.Register();

        if (args.Contains("--d2d", StringComparer.OrdinalIgnoreCase))
        {
            Direct2DBackend.Register();
        }
        else if (args.Contains("--gdi", StringComparer.OrdinalIgnoreCase))
        {
            GdiBackend.Register();
        }
        else
        {
            MewVGWin32Backend.Register();
        }

        Windows3DInterop.Register();
    }
    else if (OperatingSystem.IsMacOS())
    {
        MacOSPlatform.Register();
        MewVGMacOSBackend.Register();
    }
    else if (OperatingSystem.IsLinux())
    {
        X11Platform.Register();
        MewVGX11Backend.Register();
    }

    Application.DispatcherUnhandledException += e =>
    {
        Console.Error.WriteLine(e.Exception);
        e.Handled = true;
    };
}

static string? ReadValue(string[] args, string name)
{
    for (int i = 0; i + 1 < args.Length; i++)
    {
        if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            return args[i + 1];
        }
    }

    return null;
}
