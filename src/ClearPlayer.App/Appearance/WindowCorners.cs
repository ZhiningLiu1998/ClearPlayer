using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Controls.Chrome;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

// Shared by ClearPlayer and ClearArchive; both repositories keep an identical copy (see docs/DESIGN.md).
namespace Clear.Appearance;

/// <summary>How a window's outline is rounded.</summary>
public enum WindowCornerMode
{
    /// <summary>Not Windows: macOS rounds titled windows itself.</summary>
    None,

    /// <summary>Windows 11 with a hardware graphics adapter rounds the native frame itself, with its shadow.</summary>
    SystemRounding,

    /// <summary>
    /// Windows 10 or software rendering: the app draws the title bar and a rounded frame in the client area. The
    /// window keeps its native styles, so snapping, Win+Arrow, Alt+Space and system resizing stay native.
    /// </summary>
    AppFrame
}

/// <summary>Rounds the outline of every app window on Windows.</summary>
public static class WindowCorners
{
    /// <summary>Height of the app-drawn title bar in device-independent pixels, as the native one at 100 %.</summary>
    public const double TitleBarHeight = 32;

    /// <summary>The class an app-framed window carries; the shared styles give it the rounded frame and title bar.</summary>
    public const string AppFrameClass = "appFrame";

    private static readonly ConditionalWeakTable<Window, Outline> s_outlines = new();
    private static bool s_registered;

    /// <summary>Applies <see cref="WindowCornerMode.AppFrame"/> without Windows, so tests can measure the title bar.</summary>
    public static bool ForceAppFrame { get; set; }

    /// <summary>
    /// Call once at startup. A window that did not call <see cref="Attach"/> in its constructor is covered when it
    /// opens, with the system path only: switching it to an app frame after it is shown would move its content.
    /// </summary>
    public static void Register()
    {
        if (s_registered)
            return;
        s_registered = true;
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => Attach(window, opened: true));
    }

    /// <summary>Call from the window constructor, after InitializeComponent and before the window is shown.</summary>
    public static void Attach(Window window) => Attach(window, opened: false);

    /// <summary>What is applied to <paramref name="window"/>.</summary>
    public static WindowCornerMode ModeOf(Window window) =>
        s_outlines.TryGetValue(window, out var outline) ? outline.Mode : WindowCornerMode.None;

    public static WindowCornerMode ChooseMode(bool windows, bool windows11, GraphicsCapability monitorGraphics) =>
        !windows ? WindowCornerMode.None
        : windows11 && monitorGraphics == GraphicsCapability.Hardware ? WindowCornerMode.SystemRounding
        : WindowCornerMode.AppFrame;

    private static void Attach(Window window, bool opened)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (s_outlines.TryGetValue(window, out _))
            return;
        WindowCornerMode mode;
        if (ForceAppFrame)
            mode = WindowCornerMode.AppFrame;
        else if (OperatingSystem.IsWindows())
            mode = ChooseMode(true, OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000),
                SystemBackdropPolicy.ReadWindowsGraphics(window));
        else
            mode = WindowCornerMode.None;
        if (mode == WindowCornerMode.AppFrame && opened)
            mode = WindowCornerMode.None;

        var outline = new Outline(window);
        s_outlines.Add(window, outline);
        if (mode == WindowCornerMode.SystemRounding)
            outline.RequestSystemRounding();
        else if (mode == WindowCornerMode.AppFrame)
            outline.UseAppFrame();
    }

    private sealed class Outline(Window window)
    {
        public WindowCornerMode Mode { get; private set; }

        public void RequestSystemRounding()
        {
            if (window.TryGetPlatformHandle() is not { HandleDescriptor: "HWND", Handle: var hwnd } || hwnd == IntPtr.Zero)
                return;
            var round = RoundCorners;
            if (DwmSetWindowAttribute(hwnd, CornerPreferenceAttribute, ref round, sizeof(int)) == 0)
                Mode = WindowCornerMode.SystemRounding;
        }

        public void UseAppFrame()
        {
            // The client area takes the whole window; Windows keeps the caption, thick-frame, system-menu and
            // minimize/maximize styles and answers hit tests with native codes (caption, buttons, edges).
            window.ExtendClientAreaToDecorationsHint = true;
            window.ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.NoChrome;
            window.ExtendClientAreaTitleBarHeightHint = TitleBarHeight;
            window.Classes.Add(AppFrameClass);
            window.TemplateApplied += (_, e) =>
            {
                e.NameScope.Find<CaptionButtons>("PART_CaptionButtons")?.Attach(window);
                if (e.NameScope.Find<Image>("PART_Icon") is { } icon)
                {
                    icon.Source = window.Icon is { } windowIcon ? ToBitmap(windowIcon) : null;
                    icon.IsVisible = icon.Source is not null;
                }
            };
            // Avalonia greys the system menu's Close for windows without system chrome, which also blocks Alt+F4.
            window.Opened += (_, _) => KeepCloseCommand();
            window.PropertyChanged += (_, e) =>
            {
                if (e.Property == Window.WindowStateProperty)
                    KeepCloseCommand();
            };
            Mode = WindowCornerMode.AppFrame;
        }

        // The title bar shows the window icon when the platform can hand it over as an image; otherwise none.
        private static Bitmap? ToBitmap(WindowIcon windowIcon)
        {
            try
            {
                using var stream = new MemoryStream();
                windowIcon.Save(stream);
                stream.Position = 0;
                return new Bitmap(stream);
            }
            catch (Exception error) when (error is ArgumentException or NotSupportedException or IOException)
            {
                return null;
            }
        }

        private void KeepCloseCommand() => Dispatcher.UIThread.Post(() =>
        {
            if (OperatingSystem.IsWindows()
                && window.TryGetPlatformHandle() is { HandleDescriptor: "HWND", Handle: var hwnd } && hwnd != IntPtr.Zero)
                EnableMenuItem(GetSystemMenu(hwnd, false), CloseCommand, MenuByCommand | MenuEnabled);
        });
    }

    private const int CornerPreferenceAttribute = 33; // DWMWA_WINDOW_CORNER_PREFERENCE
    private const int RoundCorners = 2;               // DWMWCP_ROUND
    private const uint CloseCommand = 0xF060;         // SC_CLOSE
    private const uint MenuByCommand = 0x0000;        // MF_BYCOMMAND
    private const uint MenuEnabled = 0x0000;          // MF_ENABLED

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern IntPtr GetSystemMenu(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool revert);

    [DllImport("user32.dll")]
    private static extern int EnableMenuItem(IntPtr menu, uint item, uint flags);
}
