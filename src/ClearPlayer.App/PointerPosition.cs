using System.Runtime.InteropServices;
using Avalonia;

namespace ClearPlayer.App;

/// <summary>
/// Reads the screen position of the mouse pointer. The video is a native child window, so pointer
/// moves over it do not reach Avalonia; full screen uses this to bring the controls back.
/// </summary>
internal static class PointerPosition
{
    private static IntPtr _display;
    private static bool _x11Unavailable;

    /// <summary>Returns the pointer position in screen pixels, or null where it cannot be read.</summary>
    public static PixelPoint? Read()
    {
        if (OperatingSystem.IsWindows())
            return GetCursorPos(out var point) ? new PixelPoint(point.X, point.Y) : null;
        return OperatingSystem.IsLinux() ? ReadX11() : null;
    }

    private static PixelPoint? ReadX11()
    {
        if (_x11Unavailable)
            return null;
        try
        {
            if (_display == IntPtr.Zero)
                _display = XOpenDisplay(IntPtr.Zero);
            if (_display == IntPtr.Zero)
            {
                _x11Unavailable = true;
                return null;
            }
            return XQueryPointer(_display, XDefaultRootWindow(_display), out _, out _, out var x, out var y,
                out _, out _, out _)
                ? new PixelPoint(x, y)
                : null;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
            _x11Unavailable = true;
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("libX11.so.6")]
    private static extern IntPtr XOpenDisplay(IntPtr name);

    [DllImport("libX11.so.6")]
    private static extern IntPtr XDefaultRootWindow(IntPtr display);

    [DllImport("libX11.so.6")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool XQueryPointer(IntPtr display, IntPtr window, out IntPtr root, out IntPtr child,
        out int rootX, out int rootY, out int windowX, out int windowY, out uint mask);
}
