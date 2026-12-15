using System.Runtime.Versioning;

// Mew3D has no macOS surface host yet. Mew3DView is annotated as unsupported on macOS; marking the
// sample assembly the same way keeps CA1416 quiet on Windows/Linux without a custom build task.
[assembly: UnsupportedOSPlatform("macos")]
