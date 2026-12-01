using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;

// Shared by ClearPlayer and ClearArchive; both repositories keep an identical copy (see docs/DESIGN.md).
namespace Clear.Appearance;

/// <summary>How a window's outline is rounded.</summary>
public enum WindowCornerMode
{
    /// <summary>Nothing applied: not Windows, or the window is maximized, full screen or minimized.</summary>
    None,

    /// <summary>Windows 11 with a hardware graphics adapter rounds the window itself, with its shadow.</summary>
    SystemRounding,

    /// <summary>A rounded window region on the visible frame, where Windows does not round (Windows 10, VMs).</summary>
    Region
}

/// <summary>
/// Rounds the outline of every app window on Windows while keeping the native frame, caption, snapping and resizing.
/// macOS rounds titled windows itself.
/// </summary>
public static class WindowCorners
{
    /// <summary>The window corner radius in device-independent pixels, as Windows 11 uses.</summary>
    public const double Radius = 8;

    private static readonly ConditionalWeakTable<Window, Outline> s_outlines = new();
    private static bool s_registered;

    /// <summary>Call once at startup; every window opened afterwards gets the rounded outline.</summary>
    public static void Register()
    {
        if (s_registered || !OperatingSystem.IsWindows())
            return;
        s_registered = true;
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => Attach(window));
    }

    /// <summary>What is applied to <paramref name="window"/> now.</summary>
    public static WindowCornerMode ModeOf(Window window) =>
        s_outlines.TryGetValue(window, out var outline) ? outline.Mode : WindowCornerMode.None;

    public static WindowCornerMode ChooseMode(bool windows, bool windows11, GraphicsCapability monitorGraphics,
        WindowState state)
    {
        if (!windows || state is WindowState.Maximized or WindowState.FullScreen or WindowState.Minimized)
            return WindowCornerMode.None;
        return windows11 && monitorGraphics == GraphicsCapability.Hardware
            ? WindowCornerMode.SystemRounding
            : WindowCornerMode.Region;
    }

    /// <summary>
    /// The visible frame in window coordinates. <paramref name="extendedFrameBounds"/> excludes the invisible resize
    /// borders that <paramref name="windowRect"/> includes; both are in screen pixels.
    /// </summary>
    public static PixelRect VisibleFrameInWindow(PixelRect windowRect, PixelRect extendedFrameBounds)
    {
        var whole = new PixelRect(0, 0, windowRect.Width, windowRect.Height);
        if (extendedFrameBounds.Width <= 0 || extendedFrameBounds.Height <= 0)
            return whole;
        var frame = new PixelRect(extendedFrameBounds.X - windowRect.X, extendedFrameBounds.Y - windowRect.Y,
            extendedFrameBounds.Width, extendedFrameBounds.Height).Intersect(whole);
        return frame.Width > 0 && frame.Height > 0 ? frame : whole;
    }

    public static int RadiusInPixels(double scaling) => (int)Math.Round(Radius * scaling);

    private static void Attach(Window window)
    {
        if (s_outlines.TryGetValue(window, out _))
            return;
        var outline = new Outline(window);
        s_outlines.Add(window, outline);
        window.Resized += (_, _) => outline.Update();
        window.ScalingChanged += (_, _) => outline.Update();
        window.PositionChanged += (_, _) => outline.Update();
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowStateProperty)
                outline.Update();
        };
        outline.Update();
    }

    private sealed class Outline(Window window)
    {
        private bool _updating;
        private (int Width, int Height, PixelRect Frame, int Radius)? _applied;

        public WindowCornerMode Mode { get; private set; }

        public void Update()
        {
            if (!OperatingSystem.IsWindows() || _updating
                || window.TryGetPlatformHandle() is not { HandleDescriptor: "HWND", Handle: var hwnd } || hwnd == IntPtr.Zero)
                return;
            // SetWindowRgn sends WM_WINDOWPOSCHANGING/CHANGED, which can come back here.
            _updating = true;
            try
            {
                var mode = ChooseMode(true, OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000),
                    SystemBackdropPolicy.ReadWindowsGraphics(window), window.WindowState);
                // Mode and the geometry cache change only after the native call succeeded.
                if (mode != WindowCornerMode.Region && _applied is not null)
                {
                    if (SetWindowRgn(hwnd, IntPtr.Zero, true) == 0)
                        return;
                    _applied = null;
                    Mode = WindowCornerMode.None;
                }
                switch (mode)
                {
                    case WindowCornerMode.SystemRounding when Mode != WindowCornerMode.SystemRounding:
                        var round = RoundCorners;
                        if (DwmSetWindowAttribute(hwnd, CornerPreferenceAttribute, ref round, sizeof(int)) == 0)
                            Mode = WindowCornerMode.SystemRounding;
                        break;
                    case WindowCornerMode.Region:
                        if (ApplyRegion(hwnd))
                            Mode = WindowCornerMode.Region;
                        break;
                    case WindowCornerMode.None:
                        Mode = WindowCornerMode.None;
                        break;
                }
            }
            finally
            {
                _updating = false;
            }
        }

        /// <summary>True when the rounded region for the current geometry is in place.</summary>
        private bool ApplyRegion(IntPtr hwnd)
        {
            if (!GetWindowRect(hwnd, out var bounds))
                return false;
            var windowRect = new PixelRect(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
            var frameRect = DwmGetWindowAttribute(hwnd, ExtendedFrameBoundsAttribute, out var extended, Marshal.SizeOf<Rect>()) == 0
                ? new PixelRect(extended.Left, extended.Top, extended.Right - extended.Left, extended.Bottom - extended.Top)
                : default;
            var frame = VisibleFrameInWindow(windowRect, frameRect);
            var radius = RadiusInPixels(window.RenderScaling);
            var geometry = (windowRect.Width, windowRect.Height, frame, radius);
            if (_applied == geometry)
                return true;

            // The rounded visible frame plus the invisible resize band around it, so edges and corners still resize.
            var region = CreateRoundRectRgn(frame.X, frame.Y, frame.Right + 1, frame.Bottom + 1, radius * 2, radius * 2);
            var band = CreateRectRgn(0, 0, windowRect.Width, windowRect.Height);
            var inside = CreateRectRgn(frame.X, frame.Y, frame.Right, frame.Bottom);
            var combined = region != IntPtr.Zero && band != IntPtr.Zero && inside != IntPtr.Zero
                && CombineRgn(band, band, inside, CombineDifference) != RegionError
                && CombineRgn(region, region, band, CombineOr) != RegionError;
            if (band != IntPtr.Zero)
                DeleteObject(band);
            if (inside != IntPtr.Zero)
                DeleteObject(inside);
            // After a successful call the system owns the region; otherwise the window keeps its current one.
            if (combined && SetWindowRgn(hwnd, region, true) != 0)
            {
                _applied = geometry;
                return true;
            }
            if (region != IntPtr.Zero)
                DeleteObject(region);
            return false;
        }
    }

    private const int CornerPreferenceAttribute = 33;   // DWMWA_WINDOW_CORNER_PREFERENCE
    private const int RoundCorners = 2;                 // DWMWCP_ROUND
    private const int ExtendedFrameBoundsAttribute = 9; // DWMWA_EXTENDED_FRAME_BOUNDS
    private const int CombineOr = 2;                    // RGN_OR
    private const int CombineDifference = 4;            // RGN_DIFF
    private const int RegionError = 0;                  // ERROR from CombineRgn

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    private static extern int CombineRgn(IntPtr destination, IntPtr first, IntPtr second, int mode);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr handle);
}
