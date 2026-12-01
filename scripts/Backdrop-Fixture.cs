using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

// A test-owned window behind the application. It changes only when requested,
// so native blur can be checked without capturing anyone's desktop content.
public static class ClearBackdropFixture
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public IntPtr Window;
        public uint Id;
        public UIntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public Point Position;
        public uint Private;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Paint
    {
        public IntPtr Dc;
        public int Erase;
        public Rect Area;
        public int Restore;
        public int Incremental;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] Reserved;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr WindowProcedure(IntPtr window, uint message, UIntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Style;
        public WindowProcedure Procedure;
        public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        public string MenuName, ClassName;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClass(ref WindowClass windowClass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClass(string name, IntPtr instance);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint extendedStyle, string className, string name,
        uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu,
        IntPtr instance, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr window, uint message, UIntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetMessage(out Message message, IntPtr window, uint minimum, uint maximum);
    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DispatchMessage(ref Message message);
    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr window, uint message, UIntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y,
        int width, int height, uint flags);
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr window, out Rect rectangle);
    [DllImport("user32.dll")]
    public static extern bool GetClientRect(IntPtr window, out Rect rectangle);
    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromWindow(IntPtr window, int flags);
    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
    [DllImport("dwmapi.dll")]
    private static extern int DwmIsCompositionEnabled([MarshalAs(UnmanagedType.Bool)] out bool enabled);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out int value, int size);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint x, uint y, int data, UIntPtr extra);
    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr window, out Paint paint);
    [DllImport("user32.dll")]
    private static extern bool EndPaint(IntPtr window, ref Paint paint);
    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(IntPtr window, IntPtr rectangle, bool erase);
    [DllImport("user32.dll")]
    private static extern int FillRect(IntPtr dc, ref Rect rectangle, IntPtr brush);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateSolidBrush(uint color);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr value);

    private static readonly WindowProcedure Procedure = HandleMessage;
    private static readonly ManualResetEventSlim Ready = new ManualResetEventSlim(false);
    private static Thread thread;
    private static IntPtr handle;
    private static Exception failure;
    private static int pattern;
    private const uint ChangePattern = 0x8001;

    public static bool IsRunning { get { return handle != IntPtr.Zero; } }

    public sealed class NativeState
    {
        public int CompositionResult;
        public bool CompositionEnabled;
        public int HostBackdropResult;
        public int HostBackdropEnabled;
        public bool RemoteSession;
    }

    public static NativeState ReadNativeState(IntPtr applicationWindow)
    {
        var state = new NativeState();
        state.CompositionResult = DwmIsCompositionEnabled(out state.CompositionEnabled);
        state.HostBackdropResult = DwmGetWindowAttribute(
            applicationWindow, 17, out state.HostBackdropEnabled, sizeof(int));
        state.RemoteSession = GetSystemMetrics(0x1000) != 0;
        return state;
    }

    public static void ScrollWheel(IntPtr applicationWindow, int x, int y, int delta)
    {
        if (GetForegroundWindow() != applicationWindow && !SetForegroundWindow(applicationWindow))
            throw new InvalidOperationException("Cannot focus the application for the scroll check.");
        if (!SetCursorPos(x, y))
            throw new InvalidOperationException("Cannot place the pointer inside the archive list.");
        mouse_event(0x0800, 0, 0, delta, UIntPtr.Zero);
    }

    public static Rect ClientBounds(IntPtr window)
    {
        Rect bounds;
        var origin = new Point();
        if (!GetClientRect(window, out bounds) || !ClientToScreen(window, ref origin))
            throw new InvalidOperationException("The application client bounds are unavailable.");
        return new Rect { Left = origin.X, Top = origin.Y,
            Right = origin.X + bounds.Right, Bottom = origin.Y + bounds.Bottom };
    }

    public static void NotifySettingsChanged(IntPtr window)
    {
        if (!PostMessage(window, 0x001A, UIntPtr.Zero, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public static void StartBehind(IntPtr applicationWindow)
    {
        if (thread != null)
            throw new InvalidOperationException("A backdrop fixture is already running.");
        Ready.Reset();
        failure = null;
        pattern = 0;
        thread = new Thread(Run);
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!Ready.Wait(TimeSpan.FromSeconds(10)))
            throw new TimeoutException("The backdrop fixture did not create its window.");
        if (failure != null)
            throw new InvalidOperationException("The backdrop fixture could not start.", failure);
        PlaceBehind(applicationWindow);
    }

    public static void PlaceBehind(IntPtr applicationWindow)
    {
        Rect bounds;
        if (handle == IntPtr.Zero || !GetWindowRect(applicationWindow, out bounds))
            throw new InvalidOperationException("Both application and backdrop windows are required.");
        // Include the resize margin around the application without activating the fixture.
        if (!SetWindowPos(handle, applicationWindow, bounds.Left - 24, bounds.Top - 24,
            bounds.Right - bounds.Left + 48, bounds.Bottom - bounds.Top + 48, 0x0050))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public static void SetPattern(int value)
    {
        if (value != 0 && value != 1)
            throw new ArgumentOutOfRangeException("value");
        if (handle == IntPtr.Zero || !PostMessage(handle, ChangePattern, new UIntPtr((uint)value), IntPtr.Zero))
            throw new InvalidOperationException("The backdrop fixture is not running.");
    }

    public static void Stop()
    {
        if (thread == null)
            return;
        if (handle != IntPtr.Zero)
            PostMessage(handle, 0x0010, UIntPtr.Zero, IntPtr.Zero);
        if (!thread.Join(TimeSpan.FromSeconds(10)))
            throw new TimeoutException("The backdrop fixture did not exit.");
        thread = null;
        handle = IntPtr.Zero;
        if (failure != null)
            throw new InvalidOperationException("The backdrop fixture failed.", failure);
    }

    private static void Run()
    {
        var instance = GetModuleHandle(null);
        var name = "ClearBackdropFixture-" + Guid.NewGuid().ToString("N");
        bool registered = false;
        try
        {
            var windowClass = new WindowClass
            {
                Procedure = Procedure, Instance = instance, ClassName = name
            };
            if (RegisterClass(ref windowClass) == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            registered = true;
            // Tool window + no activation. No timers, frame callbacks or input hooks.
            handle = CreateWindowEx(0x08000080, name, "Clear backdrop validation",
                0x80000000, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
            if (handle == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            Ready.Set();
            Message message;
            int result;
            while ((result = GetMessage(out message, IntPtr.Zero, 0, 0)) > 0)
            {
                TranslateMessage(ref message);
                DispatchMessage(ref message);
            }
            if (result < 0)
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        catch (Exception error) { failure = error; }
        finally
        {
            if (handle != IntPtr.Zero)
                DestroyWindow(handle);
            handle = IntPtr.Zero;
            if (registered)
                UnregisterClass(name, instance);
            Ready.Set();
        }
    }

    private static IntPtr HandleMessage(IntPtr window, uint message, UIntPtr wParam, IntPtr lParam)
    {
        if (message == ChangePattern)
        {
            pattern = (int)wParam.ToUInt32();
            InvalidateRect(window, IntPtr.Zero, false);
            return IntPtr.Zero;
        }
        if (message == 0x0002)
        {
            PostQuitMessage(0);
            return IntPtr.Zero;
        }
        if (message != 0x000F)
            return DefWindowProc(window, message, wParam, lParam);
        Paint paint;
        var dc = BeginPaint(window, out paint);
        try
        {
            Rect bounds;
            GetClientRect(window, out bounds);
            int width = bounds.Right, height = bounds.Bottom;
            uint[] colors = pattern == 0
                ? new uint[] { 0xB45B28, 0x5942A8, 0x527F2C }
                : new uint[] { 0x4269C4, 0xB48B31, 0x814AB1 };
            for (int band = 0; band < 3; band++)
                Fill(dc, new Rect { Left = width * band / 3, Top = 0,
                    Right = width * (band + 1) / 3, Bottom = height }, colors[band]);
            // Fine edges make a transparent tint distinguishable from a blurred backdrop.
            for (int y = 0; y < height; y += 16)
                for (int x = 0; x < width; x += 16)
                    if (((x / 16 + y / 16 + pattern) & 1) == 0)
                        Fill(dc, new Rect { Left = x, Top = y, Right = x + 8, Bottom = y + 8 }, 0xE8E8E8);
        }
        finally { EndPaint(window, ref paint); }
        return IntPtr.Zero;
    }

    private static void Fill(IntPtr dc, Rect rectangle, uint color)
    {
        var brush = CreateSolidBrush(color);
        try { FillRect(dc, ref rectangle, brush); }
        finally { DeleteObject(brush); }
    }
}
