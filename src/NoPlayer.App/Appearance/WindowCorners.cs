using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Controls.Chrome;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

// Shared by NoPlayer and NoZip; both repositories keep an identical copy (see docs/DESIGN.md).
namespace No.Appearance;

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
        if (OperatingSystem.IsWindows())
            WindowMenuKey.Attach(window);
        if (mode == WindowCornerMode.SystemRounding)
            outline.RequestSystemRounding();
        else if (mode == WindowCornerMode.AppFrame)
            outline.UseAppFrame();
    }

    private sealed class Outline(Window window)
    {
        private Image? _icon;

        public WindowCornerMode Mode { get; private set; }

        /// <summary>The app frame's border, whose hairline is the visible edge.</summary>
        public Border? Frame { get; private set; }

        /// <summary>The template's root, whose margin keeps a maximized frame on screen.</summary>
        public Panel? Root { get; private set; }

        /// <summary>The title bar, whose laid-out bottom is where Close ends.</summary>
        public Control? TitleBar { get; private set; }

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
                Root = e.NameScope.Find<Panel>("PART_Root");
                TitleBar = e.NameScope.Find<Control>("PART_TitleBar");
                e.NameScope.Find<CaptionButtons>("PART_CaptionButtons")?.Attach(window);
                _icon = e.NameScope.Find<Image>("PART_Icon");
                ShowIcon();
                if (_icon is not null)
                    _icon.IsVisible = _icon.Source is not null;
            };
            // On a screen with another scaling the icon takes the frame for it; whether it shows stays as it is, so an
            // icon a window hides stays hidden.
            window.ScalingChanged += (_, _) => ShowIcon();
            // Avalonia greys the system menu's Close for windows without system chrome, which also blocks Alt+F4.
            window.Opened += (_, _) =>
            {
                KeepCloseCommand();
                if (OperatingSystem.IsWindows())
                    ResizeEdges.Attach(window, this);
            };
            window.PropertyChanged += (_, e) =>
            {
                if (e.Property == Window.WindowStateProperty)
                    KeepCloseCommand();
            };
            Mode = WindowCornerMode.AppFrame;
        }

        // The title bar shows the app icon's frame for its size at the window's scaling; another icon, as the platform
        // hands it over, or none when it cannot.
        private void ShowIcon()
        {
            if (_icon is { } icon)
                icon.Source = window.Icon is { } windowIcon
                    ? AppIconAssets.GetBitmap(windowIcon, AppIconAssets.Pixels(icon.Width, window.RenderScaling))
                      ?? ToBitmap(windowIcon)
                    : null;
        }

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

    // Alt+Space opens the window menu. Avalonia 11.3 drops every keyboard SC_KEYMENU, Alt+Space's included; this passes
    // it to DefWindowProc, and keeps the focused control from also taking the key. Tied to Avalonia 11.3: upstream lets
    // ' ' through itself but skips WM_SYSCHAR after a handled WM_SYSKEYDOWN, so after such an upgrade the tunnel
    // handler below would stop the menu. Then remove the hook, recheck the handler and the native Alt+Space check.
    [SupportedOSPlatform("windows")]
    private static class WindowMenuKey
    {
        public static void Attach(Window window)
        {
            Win32Properties.CustomWndProcHookCallback hook = (IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                if (message != SystemCommandMessage || (wParam.ToInt64() & 0xFFF0) != KeyMenuCommand || lParam.ToInt64() != ' ')
                    return IntPtr.Zero;
                handled = true;
                return DefWindowProcW(hwnd, message, wParam, lParam);
            };
            Win32Properties.AddWndProcHookCallback(window, hook);
            window.Closed += (_, _) => Win32Properties.RemoveWndProcHookCallback(window, hook);
            window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
            {
                if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.Alt)
                    e.Handled = true;
            }, RoutingStrategies.Tunnel);
        }
    }

    // Native windows resize from invisible borders outside the visible frame. The app frame fills the window, so
    // Avalonia's left, right and bottom resize zones would lie over the content: they answer as the content does
    // (HitTestRestoredFrame), and three transparent strips owned by the window resize it from outside. The window
    // rectangle stays the visible frame, so snapping and maximizing stay flush with the screen.
    [SupportedOSPlatform("windows")]
    private sealed class ResizeEdges
    {
        private const int LeftEdge = 0, RightEdge = 1, BottomEdge = 2;
        private const string ClassName = "No.ResizeEdge";
        private static readonly WindowProcedure s_procedure = EdgeProcedure;
        private static bool s_classRegistered;
        private readonly Window _window;
        private readonly IntPtr _hwnd;
        private readonly IntPtr[]? _strips;
        private readonly Outline _outline;

        private ResizeEdges(Window window, IntPtr hwnd, IntPtr[]? strips, Outline outline)
        {
            _window = window;
            _hwnd = hwnd;
            _strips = strips;
            _outline = outline;
        }

        public static void Attach(Window window, Outline outline)
        {
            if (window.TryGetPlatformHandle() is not { HandleDescriptor: "HWND", Handle: var hwnd } || hwnd == IntPtr.Zero)
                return;
            var edges = new ResizeEdges(window, hwnd, CreateStrips(hwnd), outline);
            // Added when the window opens, after WindowBackdrop's hook: of several hooks, Avalonia uses the last
            // one's return value.
            Win32Properties.CustomWndProcHookCallback hook = edges.OwnerHook;
            Win32Properties.AddWndProcHookCallback(window, hook);
            window.Closed += (_, _) => Win32Properties.RemoveWndProcHookCallback(window, hook);
            edges.Place();
        }

        // Null when the class or a strip cannot be created; Avalonia's own resize zones then stay.
        private static IntPtr[]? CreateStrips(IntPtr hwnd)
        {
            if (!RegisterClass())
                return null;
            var instance = GetModuleHandleW(null);
            var strips = new IntPtr[3];
            for (int edge = 0; edge < strips.Length; edge++)
            {
                // Owned popups follow the window in z-order, minimize and close with it, and stay off the taskbar.
                strips[edge] = CreateWindowExW(ToolWindow | NoActivateWindow | NoRedirectionBitmap, ClassName, null,
                    PopupStyle, 0, 0, 0, 0, hwnd, IntPtr.Zero, instance, IntPtr.Zero);
                if (strips[edge] == IntPtr.Zero)
                {
                    foreach (var created in strips.Where(s => s != IntPtr.Zero))
                        DestroyWindow(created);
                    return null;
                }
                SetWindowLongW(strips[edge], UserDataIndex, edge);
            }
            return strips;
        }

        private IntPtr OwnerHook(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == WindowPositionChangedMessage)
                Place();
            else if (message is MouseLeaveMessage or NonClientMouseLeaveMessage)
                KeepHover(message);
            else if (_strips is not null && message == HitTestMessage && RestoredAnswer(lParam) is { } code)
            {
                handled = true;
                return code;
            }
            return IntPtr.Zero;
        }

        // When the pointer moves between the client area and Minimize, Maximize or a maximized Close (buttons Windows
        // reports as non-client), Windows sends the new area's mouse move first and the old area's leave after it.
        // Avalonia 11.3 treats either leave as leaving the window, which clears the hover the move has just set until
        // the pointer moves again. Sending the same position again as the new area's move, after Avalonia has handled
        // the leave, restores it: a client leave onto a caption button, a non-client leave onto the client area.
        private void KeepHover(uint leave)
        {
            if (!IsWindowEnabled(_hwnd) || !GetCursorPos(out var cursor) || WindowFromPoint(cursor) != _hwnd)
                return;
            var code = SendMessageW(_hwnd, HitTestMessage, IntPtr.Zero, Pack(cursor));
            if (leave == MouseLeaveMessage && (code == HitMinButton || code == HitMaxButton || code == HitCloseButton))
                PostMessageW(_hwnd, NonClientMouseMoveMessage, code, Pack(cursor));
            else if (leave == NonClientMouseLeaveMessage && code == HitClient && ScreenToClient(_hwnd, ref cursor))
                PostMessageW(_hwnd, MouseMoveMessage, MouseKeys(), Pack(cursor));
        }

        private static IntPtr Pack(Point32 point) => unchecked((int)(((uint)point.Y << 16) | ((uint)point.X & 0xFFFF)));

        // WM_MOUSEMOVE's MK_* flags from the current button and Shift/Ctrl state.
        private static IntPtr MouseKeys()
        {
            int keys = 0;
            foreach (var (key, flag) in s_mouseKeys)
                if (GetKeyState(key) < 0)
                    keys |= flag;
            return keys;
        }

        private static readonly (int Key, int Flag)[] s_mouseKeys =
            [(0x01, 0x01), (0x02, 0x02), (0x10, 0x04), (0x11, 0x08), (0x04, 0x10), (0x05, 0x20), (0x06, 0x40)];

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
            if (!edgeZone && y >= r.Top + TitleBarBottom())
                return null;
            return HitTestRestoredFrame(_window, _window.PointToClient(new PixelPoint(x, y)), topRows, edgeZone);
        }

        // Where the title bar ends, in device pixels below the window's top. Layout rounding can put it a pixel below
        // 32 × scaling: at 150 % the 1-unit hairline takes 2 px and the 31-unit bar 47, so Close's last row is 48 px
        // down, where 32 × 1.5 already ended. The laid-out bar decides, rounded up; the visual under the point then
        // decides what that row answers.
        private double TitleBarBottom()
        {
            if (_outline.TitleBar is { IsEffectivelyVisible: true } bar
                && bar.TranslatePoint(new Point(0, bar.Bounds.Height), _window) is { } bottom)
                return Math.Ceiling(bottom.Y * _window.RenderScaling);
            return Math.Ceiling(TitleBarHeight * _window.RenderScaling) + 1;
        }

        private void Place()
        {
            uint style = unchecked((uint)GetWindowLongW(_hwnd, StyleIndex));
            int t = FrameWidth(_hwnd, sides: true);
            bool maximized = IsZoomed(_hwnd) && (style & ThickFrame) != 0;
            // Maximized, Windows hangs the window off screen by the full frame on every side, which this width is.
            // Avalonia's OffScreenMargin uses the frame without caption, 1 px less, which left the frame's outer
            // pixels off screen and under the taskbar. Restored and full screen: none.
            if (_outline.Root is { } root)
                root.Margin = maximized && t > 0 ? new Thickness(t / _window.RenderScaling) : default;
            if (_strips is null)
                return;
            if (!IsWindowVisible(_hwnd) || IsIconic(_hwnd) || maximized || (style & ThickFrame) == 0 || t <= 0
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

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X, Y;
    }

    private const int HitClient = 1;                           // HTCLIENT
    private static readonly IntPtr HitNowhere = 0, HitLeft = 10, HitRight = 11, HitTopLeft = 13, HitTopRight = 14,
        HitBottom = 15, HitBottomLeft = 16, HitBottomRight = 17; // HTNOWHERE … HTBOTTOMRIGHT
    private static readonly IntPtr HitMinButton = 8, HitMaxButton = 9, HitCloseButton = 20; // HTMINBUTTON, HTMAXBUTTON, HTCLOSE
    private static readonly IntPtr NoActivateAnswer = 3;       // MA_NOACTIVATE
    private const uint HitTestMessage = 0x0084;                // WM_NCHITTEST
    private const uint SystemCommandMessage = 0x0112;          // WM_SYSCOMMAND
    private const long KeyMenuCommand = 0xF100;                // SC_KEYMENU
    private const uint WindowPositionChangedMessage = 0x0047;  // WM_WINDOWPOSCHANGED
    private const uint MouseActivateMessage = 0x0021;          // WM_MOUSEACTIVATE
    private const uint MouseLeaveMessage = 0x02A3;             // WM_MOUSELEAVE
    private const uint NonClientMouseMoveMessage = 0x00A0;     // WM_NCMOUSEMOVE
    private const uint NonClientMouseLeaveMessage = 0x02A2;    // WM_NCMOUSELEAVE
    private const uint MouseMoveMessage = 0x0200;              // WM_MOUSEMOVE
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
    private static extern bool PostMessageW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point32 point);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point32 point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ScreenToClient(IntPtr hwnd, ref Point32 point);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int virtualKey);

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
