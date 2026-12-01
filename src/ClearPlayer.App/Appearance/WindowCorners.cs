using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform;
using Avalonia.Controls.Chrome;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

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
    /// window keeps its native styles, so snapping, Win+Arrow, Alt+Space and system resizing stay native; it is
    /// resized from transparent strips outside its left, right and bottom edges, as from native invisible borders.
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

    /// <summary>
    /// How a restored app frame answers Windows' hit test at <paramref name="point"/> (client coordinates), or null to
    /// keep Avalonia's answer. <paramref name="topRows"/> and <paramref name="edgeZone"/> say whether Avalonia puts the
    /// point in its top resize rows or in its left, right or bottom resize zone, which lie inside the visible frame.
    /// <list type="bullet">
    /// <item>Below the top rows Close answers 1 (HTCLIENT), so Avalonia's button takes its hover, press and click with
    /// no seam; the top rows resize over it as over the other buttons. A maximized window keeps HTCLOSE up to the
    /// screen corner.</item>
    /// <item>In an edge zone, the frame's hairline resizes, as a native frame's visible edge does (10, 11, 15, 16, 17);
    /// anything else drawn answers its <c>NonClientHitTestResult</c>: 2 (HTCAPTION) on the title bar, 1 for
    /// content.</item>
    /// <item>Where nothing is drawn (outside the rounded corners), in the top rows and elsewhere, Avalonia's answer
    /// stays.</item>
    /// </list>
    /// </summary>
    public static int? HitTestRestoredFrame(Window window, Point point, bool topRows, bool edgeZone)
    {
        ArgumentNullException.ThrowIfNull(window);
        var visual = window.GetVisualAt(point, v => v is not IInputElement e || (e.IsHitTestVisible && e.IsEffectivelyVisible));
        if (visual is null)
            return null;
        if (topRows)
            return null;
        var value = Win32Properties.GetNonClientHitTestResult(visual);
        if (value == Win32Properties.Win32HitTestValue.Close)
            return HitClient;
        if (!edgeZone)
            return null;
        if (s_outlines.TryGetValue(window, out var outline) && outline.Frame is { } frame
            && frame.TranslatePoint(default, window) is { } origin)
        {
            var bounds = new Rect(origin, frame.Bounds.Size);
            var line = frame.BorderThickness;
            bool left = point.X < bounds.Left + line.Left, right = point.X >= bounds.Right - line.Right;
            bool bottom = point.Y >= bounds.Bottom - line.Bottom;
            if (left || right || bottom)
                return bottom ? (left ? 16 : right ? 17 : 15) : left ? 10 : 11;
        }
        return value == Win32Properties.Win32HitTestValue.Nowhere ? HitClient : (int)value;
    }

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

        /// <summary>The app frame's border, whose hairline is the visible edge.</summary>
        public Border? Frame { get; private set; }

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
                Frame = e.NameScope.Find<Border>("PART_Frame");
                e.NameScope.Find<CaptionButtons>("PART_CaptionButtons")?.Attach(window);
                if (e.NameScope.Find<Image>("PART_Icon") is { } icon)
                {
                    icon.Source = window.Icon is { } windowIcon ? ToBitmap(windowIcon) : null;
                    icon.IsVisible = icon.Source is not null;
                }
            };
            // Avalonia greys the system menu's Close for windows without system chrome, which also blocks Alt+F4.
            window.Opened += (_, _) =>
            {
                KeepCloseCommand();
                if (OperatingSystem.IsWindows())
                    ResizeEdges.Attach(window);
            };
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

    // Native windows resize from invisible borders outside the visible frame. The app frame fills the window, so
    // Avalonia's left, right and bottom resize zones would lie over the content: they answer as the content does
    // (HitTestRestoredFrame), and three transparent strips owned by the window resize it from outside. The window
    // rectangle stays the visible frame, so snapping and maximizing stay flush with the screen.
    [SupportedOSPlatform("windows")]
    private sealed class ResizeEdges
    {
        private const int LeftEdge = 0, RightEdge = 1, BottomEdge = 2;
        private const string ClassName = "Clear.ResizeEdge";
        private static readonly WindowProcedure s_procedure = EdgeProcedure;
        private static bool s_classRegistered;
        private readonly Window _window;
        private readonly IntPtr _hwnd;
        private readonly IntPtr[] _strips;

        private ResizeEdges(Window window, IntPtr hwnd, IntPtr[] strips)
        {
            _window = window;
            _hwnd = hwnd;
            _strips = strips;
        }

        public static void Attach(Window window)
        {
            if (window.TryGetPlatformHandle() is not { HandleDescriptor: "HWND", Handle: var hwnd } || hwnd == IntPtr.Zero
                || !RegisterClass())
                return;
            var instance = GetModuleHandleW(null);
            var strips = new IntPtr[3];
            for (int edge = 0; edge < strips.Length; edge++)
            {
                // Owned popups follow the window in z-order, minimize and close with it, and stay off the taskbar.
                strips[edge] = CreateWindowExW(ToolWindow | NoActivateWindow | NoRedirectionBitmap, ClassName, null,
                    PopupStyle, 0, 0, 0, 0, hwnd, IntPtr.Zero, instance, IntPtr.Zero);
                if (strips[edge] == IntPtr.Zero)
                {
                    // Without the strips, Avalonia's own resize zones stay.
                    foreach (var created in strips.Where(s => s != IntPtr.Zero))
                        DestroyWindow(created);
                    return;
                }
                SetWindowLongW(strips[edge], UserDataIndex, edge);
            }
            var edges = new ResizeEdges(window, hwnd, strips);
            // Added when the window opens, after WindowBackdrop's hook: of several hooks, Avalonia uses the last
            // one's return value.
            Win32Properties.CustomWndProcHookCallback hook = edges.OwnerHook;
            Win32Properties.AddWndProcHookCallback(window, hook);
            window.Closed += (_, _) => Win32Properties.RemoveWndProcHookCallback(window, hook);
            edges.Place();
        }

        private IntPtr OwnerHook(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == WindowPositionChangedMessage)
                Place();
            else if (message == HitTestMessage && RestoredAnswer(lParam) is { } code)
            {
                handled = true;
                return code;
            }
            return IntPtr.Zero;
        }

        private int? RestoredAnswer(IntPtr lParam)
        {
            if (_window.WindowState != WindowState.Normal || !GetWindowRect(_hwnd, out var r))
                return null;
            int x = unchecked((short)lParam.ToInt64()), y = unchecked((short)(lParam.ToInt64() >> 16));
            if (x < r.Left || x >= r.Right || y < r.Top || y >= r.Bottom)
                return null;
            int side = FrameWidth(_hwnd, sides: true), top = FrameWidth(_hwnd, sides: false);
            bool topRows = y < r.Top + top;
            bool edgeZone = !topRows && (x < r.Left + side || x >= r.Right - side || y >= r.Bottom - side);
            // Below the title bar only the edge zones change; Close sits in the title bar.
            if (!edgeZone && y >= r.Top + Math.Ceiling(TitleBarHeight * _window.RenderScaling))
                return null;
            return HitTestRestoredFrame(_window, _window.PointToClient(new PixelPoint(x, y)), topRows, edgeZone);
        }

        private void Place()
        {
            uint style = unchecked((uint)GetWindowLongW(_hwnd, StyleIndex));
            int t = FrameWidth(_hwnd, sides: true);
            if (!IsWindowVisible(_hwnd) || IsIconic(_hwnd) || IsZoomed(_hwnd) || (style & ThickFrame) == 0 || t <= 0
                || !GetWindowRect(_hwnd, out var r))
            {
                foreach (var strip in _strips)
                    ShowWindow(strip, HideCommand);
                return;
            }
            int width = r.Right - r.Left, height = r.Bottom - r.Top;
            Move(_strips[LeftEdge], r.Left - t, r.Top, t, height + t);
            Move(_strips[RightEdge], r.Right, r.Top, t, height + t);
            Move(_strips[BottomEdge], r.Left, r.Bottom, width, t);
        }

        private static void Move(IntPtr strip, int x, int y, int width, int height) =>
            SetWindowPos(strip, IntPtr.Zero, x, y, width, height, NoZOrder | NoActivate | ShowWindowFlag);

        // The widths Avalonia's resize zones use: the frame AdjustWindowRectExForDpi adds for the window style on the
        // sides and bottom, and for a thick frame without caption on the top rows.
        private static int FrameWidth(IntPtr hwnd, bool sides)
        {
            var rect = default(Rect32);
            uint style = sides ? unchecked((uint)GetWindowLongW(hwnd, StyleIndex)) : OverlappedWindow & ~Caption;
            if (!AdjustWindowRectExForDpi(ref rect, style, false, 0, GetDpiForWindow(hwnd)))
                return 0;
            return sides ? rect.Right : -rect.Top;
        }

        private static bool RegisterClass()
        {
            if (s_classRegistered)
                return true;
            var windowClass = new WindowClass
            {
                Size = (uint)Marshal.SizeOf<WindowClass>(),
                Procedure = Marshal.GetFunctionPointerForDelegate(s_procedure),
                Instance = GetModuleHandleW(null),
                ClassName = ClassName,
            };
            s_classRegistered = RegisterClassExW(ref windowClass) != 0 || Marshal.GetLastPInvokeError() == ClassAlreadyExists;
            return s_classRegistered;
        }

        private static IntPtr EdgeProcedure(IntPtr strip, uint message, IntPtr wParam, IntPtr lParam)
        {
            switch (message)
            {
                case HitTestMessage:
                    return EdgeHit(strip, lParam);
                case MouseActivateMessage:
                    return NoActivateAnswer;
                case NonClientLeftButtonDownMessage or NonClientLeftButtonDoubleClickMessage:
                    var owner = GetWindow(strip, OwnerCommand);
                    if (owner != IntPtr.Zero && IsWindowEnabled(owner))
                    {
                        SetForegroundWindow(owner);
                        // The window's own DefWindowProc runs the native resize, or the vertical maximize on a
                        // double click of the bottom edge.
                        SendMessageW(owner, message, wParam, lParam);
                    }
                    return IntPtr.Zero;
                default:
                    return DefWindowProcW(strip, message, wParam, lParam);
            }
        }

        private static IntPtr EdgeHit(IntPtr strip, IntPtr lParam)
        {
            var owner = GetWindow(strip, OwnerCommand);
            if (owner == IntPtr.Zero || !IsWindowEnabled(owner) || !GetWindowRect(strip, out var r))
                return HitNowhere;
            int y = unchecked((short)(lParam.ToInt64() >> 16));
            int corner = r.Right - r.Left;
            return GetWindowLongW(strip, UserDataIndex) switch
            {
                LeftEdge => y < r.Top + corner ? HitTopLeft : y >= r.Bottom - corner ? HitBottomLeft : HitLeft,
                RightEdge => y < r.Top + corner ? HitTopRight : y >= r.Bottom - corner ? HitBottomRight : HitRight,
                _ => HitBottom,
            };
        }
    }

    private delegate IntPtr WindowProcedure(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Size;
        public uint Style;
        public IntPtr Procedure;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public string? ClassName;
        public IntPtr SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32
    {
        public int Left, Top, Right, Bottom;
    }

    private const int HitClient = 1;                           // HTCLIENT
    private static readonly IntPtr HitNowhere = 0, HitLeft = 10, HitRight = 11, HitTopLeft = 13, HitTopRight = 14,
        HitBottom = 15, HitBottomLeft = 16, HitBottomRight = 17; // HTNOWHERE … HTBOTTOMRIGHT
    private static readonly IntPtr NoActivateAnswer = 3;       // MA_NOACTIVATE
    private const uint HitTestMessage = 0x0084;                // WM_NCHITTEST
    private const uint WindowPositionChangedMessage = 0x0047;  // WM_WINDOWPOSCHANGED
    private const uint MouseActivateMessage = 0x0021;          // WM_MOUSEACTIVATE
    private const uint NonClientLeftButtonDownMessage = 0x00A1;        // WM_NCLBUTTONDOWN
    private const uint NonClientLeftButtonDoubleClickMessage = 0x00A3; // WM_NCLBUTTONDBLCLK
    private const uint PopupStyle = 0x80000000;                // WS_POPUP
    private const uint ThickFrame = 0x00040000;                // WS_THICKFRAME
    private const uint Caption = 0x00C00000;                   // WS_CAPTION
    private const uint OverlappedWindow = 0x00CF0000;          // WS_OVERLAPPEDWINDOW
    private const uint ToolWindow = 0x00000080;                // WS_EX_TOOLWINDOW
    private const uint NoActivateWindow = 0x08000000;          // WS_EX_NOACTIVATE
    private const uint NoRedirectionBitmap = 0x00200000;       // WS_EX_NOREDIRECTIONBITMAP
    private const int StyleIndex = -16;                        // GWL_STYLE
    private const int UserDataIndex = -21;                     // GWLP_USERDATA
    private const uint OwnerCommand = 4;                       // GW_OWNER
    private const int HideCommand = 0;                         // SW_HIDE
    private const uint NoZOrder = 0x0004, NoActivate = 0x0010, ShowWindowFlag = 0x0040; // SWP_*
    private const int ClassAlreadyExists = 1410;               // ERROR_CLASS_ALREADY_EXISTS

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

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WindowClass windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string className, string? windowName, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect32 rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLongW(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLongW(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustWindowRectExForDpi(ref Rect32 rect, uint style,
        [MarshalAs(UnmanagedType.Bool)] bool menu, uint exStyle, uint dpi);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? moduleName);
}
