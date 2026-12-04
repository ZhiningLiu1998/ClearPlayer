using System.Runtime.InteropServices;

namespace NoPlayer.App.Controls;

/// <summary>
/// Windows only. VLC draws in windows of its own thread that keep the pointer even with VLC's mouse handling off, so
/// clicks and the wheel over the picture would never reach the app. Disabling the holder window around them, which
/// belongs to the app's thread, disables them with it, and Windows passes their pointer input to the holder's parent,
/// the app's window. Nothing is sent to VLC's thread, and the picture, keyboard focus and file drops are unchanged.
/// </summary>
internal static class PointerPassThrough
{
    private const int GwlStyle = -16;
    private const long WsChild = 0x40000000;

    /// <summary>Disables <paramref name="window"/> when it is a child window; a top-level window is left alone.</summary>
    public static void Disable(IntPtr window)
    {
        if (window != IntPtr.Zero && (GetWindowLongPtr(window, GwlStyle).ToInt64() & WsChild) != 0)
            EnableWindow(window, false);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll")]
    private static extern bool EnableWindow(IntPtr window, bool enable);
}
