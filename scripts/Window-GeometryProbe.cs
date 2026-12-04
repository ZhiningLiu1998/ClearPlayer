using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

// Test-side observations of the packaged application's native window.
// A requested DWM corner preference is not evidence of visible rounding.
public static class ClearWindowGeometryProbe
{
    public static object CompareHoverPixels(int[] rest, int[] reference, int[] actual)
    {
        if (rest == null || reference == null || actual == null || rest.Length == 0 ||
            rest.Length != reference.Length || rest.Length != actual.Length)
            throw new ArgumentException("Hover comparison requires three equally sized, nonempty pixel samples.");
        int changed = 0, matching = 0;
        for (int index = 0; index < rest.Length; index++)
        {
            int referenceChange = 0, actualDifference = 0;
            for (int shift = 0; shift <= 16; shift += 8)
            {
                int expected = (reference[index] >> shift) & 255;
                referenceChange = Math.Max(referenceChange,
                    Math.Abs(expected - ((rest[index] >> shift) & 255)));
                actualDifference = Math.Max(actualDifference,
                    Math.Abs(expected - ((actual[index] >> shift) & 255)));
            }
            if (referenceChange > 2)
            {
                changed++;
                if (actualDifference <= 2) matching++;
            }
        }
        int minimum = Math.Max(12, (int)Math.Ceiling(rest.Length * 0.05));
        double agreement = changed == 0 ? 0 : matching / (double)changed;
        return new {
            sampledPixels = rest.Length, changedPixels = changed, matchingPixels = matching,
            minimumChangedPixels = minimum, agreement,
            passed = changed >= minimum && agreement >= 0.98
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Point
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Key, Scan;
        public uint Flags, Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputData Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public Rect CaretBounds;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint Size;
        public Rect Bounds, WorkArea;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public uint Size, Flags;
        public IntPtr Handle;
        public Point Position;
    }

    public sealed class CursorObservation
    {
        public string Name;
        public long Handle;
        public Point Position;
    }

    public sealed class ResizeEdgeObservation
    {
        public long Handle, Owner;
        public uint Style, ExtendedStyle;
        public bool Visible;
        public Rect Bounds;
    }

    public sealed class MenuObservation
    {
        public uint ThreadId, Flags;
        public long Active, Focus, MenuOwner, Foreground;
        public string MenuOwnerClass, ForegroundClass;
        public bool PopupVisible;
        public long[] PopupWindows;
    }

    public sealed class CornerRow
    {
        public int Offset;
        public int TopLeft, TopRight, BottomLeft, BottomRight;
    }

    public sealed class Observation
    {
        public Rect WindowBounds, FrameBounds, RegionBounds, SystemFrame, CaptionlessSystemFrame;
        public uint Dpi, WindowStyle, ExtendedStyle;
        public bool Maximized, Minimized, Foreground, Visible;
        public int FrameBoundsResult, CornerPreferenceResult, CornerPreference, RegionKind;
        public List<CornerRow> RegionRows = new List<CornerRow>();
        public List<CornerRow> VisibleFrameRows = new List<CornerRow>();
        public CursorObservation Cursor;
        public List<ResizeEdgeObservation> ResizeEdges = new List<ResizeEdgeObservation>();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr window, out Rect bounds);
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AdjustWindowRectExForDpi(ref Rect bounds, uint style,
        bool menu, uint extendedStyle, uint dpi);
    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")]
    private static extern IntPtr GetSystemMenu(IntPtr window, bool revert);
    [DllImport("user32.dll")]
    private static extern uint GetMenuState(IntPtr menu, uint item, uint flags);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr window, uint message, UIntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, UIntPtr wParam,
        IntPtr lParam, uint flags, uint timeout, out UIntPtr result);
    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, System.Text.StringBuilder text, int capacity);
    private delegate bool EnumWindowCallback(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowCallback callback, IntPtr parameter);
    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint threadId, EnumWindowCallback callback, IntPtr parameter);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursorW(IntPtr instance, IntPtr resource);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    private static extern bool ReadSystemParameter(uint action, uint parameter, out int value, uint flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    private static extern bool WriteSystemParameter(uint action, uint parameter, IntPtr value, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y,
        int width, int height, uint flags);
    [DllImport("user32.dll")]
    private static extern int GetWindowRgn(IntPtr window, IntPtr region);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")]
    private static extern int GetRgnBox(IntPtr region, out Rect bounds);
    [DllImport("gdi32.dll")]
    private static extern bool PtInRegion(IntPtr region, int x, int y);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect value, int size);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    public static void RequestState(IntPtr window, int command)
    {
        // The same system commands used by the native caption and window menu.
        if (command != 0xF030 && command != 0xF020 && command != 0xF120)
            throw new ArgumentOutOfRangeException("command");
        if (!PostMessage(window, 0x0112, new UIntPtr((uint)command), IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot request the application window state.");
    }

    public static bool SystemCommandEnabled(IntPtr window, uint command)
    {
        uint state = GetMenuState(GetSystemMenu(window, false), command, 0);
        return state != UInt32.MaxValue && (state & 3) == 0;
    }

    public static bool FullWindowDragging()
    {
        int value;
        if (!ReadSystemParameter(0x0026, 0, out value, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot read the live-dragging setting.");
        return value != 0;
    }

    public static void SetFullWindowDragging(bool enabled)
    {
        // Session only: do not persist a smoke-test setting in the user profile.
        if (!WriteSystemParameter(0x0025, enabled ? 1u : 0u, IntPtr.Zero, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot set live window dragging.");
    }

    public static Point FindDragPoint(IntPtr window, int hitTest, bool preferOuter = true)
    {
        if (hitTest != 2 && (hitTest < 10 || hitTest > 17))
            throw new ArgumentOutOfRangeException("hitTest");
        var geometry = Read(window);
        var bounds = geometry.WindowBounds;
        int scan = (int)Math.Ceiling(32 * geometry.Dpi / 96.0);
        bool left = hitTest == 10 || hitTest == 13 || hitTest == 16;
        bool right = hitTest == 11 || hitTest == 14 || hitTest == 17;
        bool top = hitTest == 2 || hitTest == 12 || hitTest == 13 || hitTest == 14;
        bool bottom = hitTest == 15 || hitTest == 16 || hitTest == 17;
        // Scan real on-screen points, including the app frame's owned outer resize strips.
        // Do not send WM_NCLBUTTONDOWN directly; it would bypass the region's pointer hit area.
        for (int pass = 0; pass <= 1; pass++)
        {
            int outside = preferOuter && geometry.ResizeEdges.Count != 0 ? 1 - pass : pass;
            if (outside != 0 && !left && !right && !bottom) continue;
            for (int dy = 0; dy < scan; dy++)
                for (int dx = 0; dx < scan; dx++)
                {
                    var point = new Point
                    {
                        X = left ? bounds.Left + (outside == 0 ? dx : -1 - dx) :
                            right ? bounds.Right + (outside == 0 ? -1 - dx : dx) :
                            (bounds.Left + bounds.Right) / 2 + dx,
                        Y = top ? bounds.Top + dy :
                            bottom ? bounds.Bottom + (outside == 0 ? -1 - dy : dy) :
                            (bounds.Top + bounds.Bottom) / 2 + dy
                    };
                    var target = PointerTarget(window, point);
                    if (target == IntPtr.Zero) continue;
                    var packed = new IntPtr(unchecked((int)(((uint)point.Y & 0xffff) << 16 | ((uint)point.X & 0xffff))));
                    UIntPtr actual;
                    if (SendMessageTimeout(target, 0x0084, UIntPtr.Zero, packed, 2, 500, out actual) != IntPtr.Zero
                        && actual.ToUInt64() == (ulong)hitTest)
                        return point;
                }
        }
        throw new InvalidOperationException("No native pointer hit area found for hit test " + hitTest + ".");
    }

    public static void Drag(Point from, int dx, int dy, Action<int> captureStep, bool nativeMoveSize)
    {
        if (!SetCursorPos(from.X, from.Y))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot position the test pointer.");
        Thread.Sleep(80);
        uint processId;
        uint threadId = GetWindowThreadProcessId(WindowFromPoint(from), out processId);
        MouseButton(true);
        try
        {
            if (nativeMoveSize)
            {
                var started = System.Diagnostics.Stopwatch.StartNew();
                while (true)
                {
                    var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf(typeof(GuiThreadInfo)) };
                    if (!GetGUIThreadInfo(threadId, ref info))
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot observe the native drag loop.");
                    if ((info.Flags & 2) != 0 && info.MoveSize != IntPtr.Zero)
                        break;
                    if (started.Elapsed.TotalSeconds >= 10)
                        throw new InvalidOperationException("The native move/resize loop did not start before pointer movement.");
                    Thread.Sleep(20);
                }
            }
            else
                Thread.Sleep(80);
            for (int step = 1; step <= 6; step++)
            {
                if (!SetCursorPos(from.X + dx * step / 6, from.Y + dy * step / 6))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot drag the test pointer.");
                Thread.Sleep(captureStep == null ? 50 : 120);
                if (captureStep != null) captureStep(step);
            }
        }
        finally { MouseButton(false); }
    }

    public static void RestoreBounds(IntPtr window, Rect bounds)
    {
        if (!SetWindowPos(window, IntPtr.Zero, bounds.Left, bounds.Top,
            bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, 0x0014))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot restore test window bounds.");
    }

    public static void Click(Point point, bool right)
    {
        if (!SetCursorPos(point.X, point.Y))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot position the test pointer.");
        MouseButton(true, right);
        try { Thread.Sleep(60); }
        finally { MouseButton(false, right); }
    }

    public static void MovePointer(Point point)
    {
        if (!SetCursorPos(point.X, point.Y))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public static void DoubleClick(Point point)
    {
        Click(point, false);
        Thread.Sleep((int)Math.Min(80u, GetDoubleClickTime() / 4));
        Click(point, false);
    }

    public static void InspectCaptionButton(Point point, Point cancelTo, Action<bool> capture)
    {
        if (capture == null) throw new ArgumentNullException("capture");
        if (!SetCursorPos(point.X, point.Y))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot hover the caption button.");
        Thread.Sleep(180);
        capture(false);
        MouseButton(true);
        try
        {
            Thread.Sleep(120);
            capture(true);
        }
        finally
        {
            // Release away from the button so a pressed-state capture does not invoke its action.
            try
            {
                if (!SetCursorPos(cancelTo.X, cancelTo.Y))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot cancel the caption press.");
                Thread.Sleep(80);
            }
            finally { MouseButton(false); }
        }
    }

    public static IntPtr PointerTarget(IntPtr window, Point point)
    {
        var target = GetAncestor(WindowFromPoint(point), 2);
        if (target == window) return target;
        if (target == IntPtr.Zero || GetWindow(target, 4) != window) return IntPtr.Zero;
        var name = new System.Text.StringBuilder(128);
        GetClassName(target, name, name.Capacity);
        return name.ToString() == "No.ResizeEdge" ? target : IntPtr.Zero;
    }

    public static int HitTest(IntPtr window, Point point)
    {
        var target = PointerTarget(window, point);
        if (target == IntPtr.Zero)
            throw new InvalidOperationException("The pointer target is not on the application or its resize strips.");
        var packed = new IntPtr(unchecked((int)(((uint)point.Y & 0xffff) << 16 | ((uint)point.X & 0xffff))));
        UIntPtr result;
        if (SendMessageTimeout(target, 0x0084, UIntPtr.Zero, packed, 2, 500, out result) == IntPtr.Zero)
            throw new InvalidOperationException("The window did not answer the native hit test.");
        return unchecked((int)result.ToUInt64());
    }

    public static void Activate(IntPtr window)
    {
        SetForegroundWindow(window);
        var timer = Stopwatch.StartNew();
        while (GetForegroundWindow() != window && timer.ElapsedMilliseconds < 3000)
            Thread.Sleep(50);
        if (GetForegroundWindow() != window)
            throw new InvalidOperationException("The application is not foreground for the native input check: " +
                ReadMenuState(window).ForegroundClass + ".");
    }

    public static void KeyChord(IntPtr window, ushort modifier, ushort key)
    {
        Activate(window);
        try
        {
            if (modifier != 0) Key(modifier, false);
            Key(key, false);
        }
        finally
        {
            try { Key(key, true); }
            finally { if (modifier != 0) Key(modifier, true); }
        }
    }

    private static void Key(ushort key, bool up)
    {
        bool extended = (key >= 0x21 && key <= 0x2e) || key == 0x5b || key == 0x5c;
        var input = new Input { Type = 1, Data = new InputData
            { Keyboard = new KeyboardInput { Key = key, Flags = (up ? 2u : 0u) | (extended ? 1u : 0u) } } };
        if (SendInput(1, new[] { input }, Marshal.SizeOf(typeof(Input))) != 1)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot send the test keyboard input.");
    }

    public static MenuObservation ReadMenuState(IntPtr window)
    {
        uint processId;
        uint threadId = GetWindowThreadProcessId(window, out processId);
        var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf(typeof(GuiThreadInfo)) };
        if (!GetGUIThreadInfo(threadId, ref info))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot inspect the native system menu.");
        var foreground = GetForegroundWindow();
        var ownerClass = new System.Text.StringBuilder(128);
        var foregroundClass = new System.Text.StringBuilder(128);
        if (info.MenuOwner != IntPtr.Zero) GetClassName(info.MenuOwner, ownerClass, ownerClass.Capacity);
        if (foreground != IntPtr.Zero) GetClassName(foreground, foregroundClass, foregroundClass.Capacity);
        var popups = new List<long>();
        if (!EnumThreadWindows(threadId, (candidate, parameter) =>
        {
            if (IsWindowVisible(candidate))
            {
                var name = new System.Text.StringBuilder(128);
                GetClassName(candidate, name, name.Capacity);
                if (name.ToString() == "#32768") popups.Add(candidate.ToInt64());
            }
            return true;
        }, IntPtr.Zero))
            throw new InvalidOperationException("Cannot inspect the native menu popup windows.");
        return new MenuObservation
        {
            ThreadId = threadId, Flags = info.Flags,
            Active = info.Active.ToInt64(), Focus = info.Focus.ToInt64(),
            MenuOwner = info.MenuOwner.ToInt64(), Foreground = foreground.ToInt64(),
            MenuOwnerClass = ownerClass.ToString(), ForegroundClass = foregroundClass.ToString(),
            PopupVisible = popups.Count != 0, PopupWindows = popups.ToArray()
        };
    }

    public static bool SystemMenuVisible(IntPtr window)
    {
        var state = ReadMenuState(window);
        return (state.Flags & 8) != 0 && state.MenuOwner == window.ToInt64() && state.PopupVisible;
    }

    public static Rect WorkArea(IntPtr window)
    {
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf(typeof(MonitorInfo)) };
        if (!GetMonitorInfo(MonitorFromWindow(window, 2), ref info))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot locate the window monitor work area.");
        return info.WorkArea;
    }

    private static void MouseButton(bool down, bool right = false)
    {
        uint flags = right ? (down ? 0x0008u : 0x0010u) : (down ? 0x0002u : 0x0004u);
        var input = new Input { Data = new InputData { Mouse = new MouseInput { Flags = flags } } };
        if (SendInput(1, new[] { input }, Marshal.SizeOf(typeof(Input))) != 1)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot send the test mouse button.");
    }

    public static Observation Read(IntPtr window)
    {
        var result = new Observation();
        if (!GetWindowRect(window, out result.WindowBounds))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot measure the application window.");
        result.Dpi = GetDpiForWindow(window);
        result.WindowStyle = unchecked((uint)GetWindowLongPtr(window, -16).ToInt64());
        result.ExtendedStyle = unchecked((uint)GetWindowLongPtr(window, -20).ToInt64());
        if (!AdjustWindowRectExForDpi(ref result.SystemFrame, result.WindowStyle, false, 0, result.Dpi) ||
            !AdjustWindowRectExForDpi(ref result.CaptionlessSystemFrame,
                result.WindowStyle & ~0x00C00000u, false, 0, result.Dpi))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot inspect the system resize frame.");
        result.Maximized = IsZoomed(window);
        result.Minimized = IsIconic(window);
        result.Foreground = GetForegroundWindow() == window;
        result.Visible = IsWindowVisible(window);
        result.Cursor = ReadCursor();
        EnumWindows((candidate, parameter) =>
        {
            if (GetWindow(candidate, 4) != window) return true;
            var name = new System.Text.StringBuilder(128);
            GetClassName(candidate, name, name.Capacity);
            if (name.ToString() != "No.ResizeEdge") return true;
            var edge = new ResizeEdgeObservation
            {
                Handle = candidate.ToInt64(),
                Owner = window.ToInt64(),
                Style = unchecked((uint)GetWindowLongPtr(candidate, -16).ToInt64()),
                ExtendedStyle = unchecked((uint)GetWindowLongPtr(candidate, -20).ToInt64()),
                Visible = IsWindowVisible(candidate)
            };
            GetWindowRect(candidate, out edge.Bounds);
            result.ResizeEdges.Add(edge);
            return true;
        }, IntPtr.Zero);
        result.FrameBoundsResult = DwmGetWindowAttribute(window, 9, out result.FrameBounds, Marshal.SizeOf(typeof(Rect)));
        result.CornerPreferenceResult = DwmGetWindowAttribute(window, 33, out result.CornerPreference, sizeof(int));
        var region = CreateRectRgn(0, 0, 0, 0);
        if (region == IntPtr.Zero)
            throw new InvalidOperationException("Cannot allocate a region for the window geometry observation.");
        try
        {
            result.RegionKind = GetWindowRgn(window, region);
            if (result.RegionKind > 1)
            {
                GetRgnBox(region, out result.RegionBounds);
                result.RegionRows = ReadRows(region, result.RegionBounds, result.Dpi);
                if (result.FrameBoundsResult == 0)
                {
                    var frame = new Rect
                    {
                        Left = result.FrameBounds.Left - result.WindowBounds.Left,
                        Top = result.FrameBounds.Top - result.WindowBounds.Top,
                        Right = result.FrameBounds.Right - result.WindowBounds.Left,
                        Bottom = result.FrameBounds.Bottom - result.WindowBounds.Top
                    };
                    result.VisibleFrameRows = ReadRows(region, frame, result.Dpi);
                }
            }
        }
        finally { DeleteObject(region); }
        return result;
    }

    private static CursorObservation ReadCursor()
    {
        var info = new CursorInfo { Size = (uint)Marshal.SizeOf(typeof(CursorInfo)) };
        if (!GetCursorInfo(ref info)) return new CursorObservation { Name = "Unknown" };
        var result = new CursorObservation
        {
            Name = (info.Flags & 1) == 0 ? "Hidden" : "Other",
            Handle = info.Handle.ToInt64(),
            Position = info.Position
        };
        if (result.Name == "Hidden") return result;
        foreach (var cursor in new[]
        {
            new { Id = 32512, Name = "Arrow" },
            new { Id = 32644, Name = "SizeWE" },
            new { Id = 32645, Name = "SizeNS" },
            new { Id = 32642, Name = "SizeNWSE" },
            new { Id = 32643, Name = "SizeNESW" }
        })
            if (info.Handle == LoadCursorW(IntPtr.Zero, new IntPtr(cursor.Id)))
                result.Name = cursor.Name;
        return result;
    }

    private static List<CornerRow> ReadRows(IntPtr region, Rect bounds, uint dpi)
    {
        var rows = new List<CornerRow>();
        int limit = Math.Min((int)Math.Ceiling(24 * dpi / 96.0),
            Math.Min(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top) / 2);
        for (int offset = 0; offset < limit; offset++)
            rows.Add(new CornerRow
            {
                Offset = offset,
                TopLeft = Inset(region, bounds.Left, bounds.Top + offset, 1, limit),
                TopRight = Inset(region, bounds.Right - 1, bounds.Top + offset, -1, limit),
                BottomLeft = Inset(region, bounds.Left, bounds.Bottom - offset - 1, 1, limit),
                BottomRight = Inset(region, bounds.Right - 1, bounds.Bottom - offset - 1, -1, limit)
            });
        return rows;
    }

    private static int Inset(IntPtr region, int x, int y, int direction, int limit)
    {
        for (int offset = 0; offset < limit; offset++)
            if (PtInRegion(region, x + direction * offset, y))
                return offset;
        return limit;
    }
}
