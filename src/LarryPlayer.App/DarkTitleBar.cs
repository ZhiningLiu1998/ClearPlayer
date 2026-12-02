using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace LarryPlayer.App;

/// <summary>Uses the dark title bar on Windows 10; Avalonia applies it itself only on Windows 11.</summary>
internal static class DarkTitleBar
{
    private const int UseImmersiveDarkMode = 20;           // Windows 10 2004 and later
    private const int UseImmersiveDarkModeBefore2004 = 19; // Windows 10 1809 to 1909

    public static void Apply(Window window)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763) || OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            return;
        if (window.TryGetPlatformHandle() is not { HandleDescriptor: "HWND", Handle: var hwnd } || hwnd == IntPtr.Zero)
            return;
        var enabled = 1;
        if (DwmSetWindowAttribute(hwnd, UseImmersiveDarkMode, ref enabled, sizeof(int)) != 0)
            DwmSetWindowAttribute(hwnd, UseImmersiveDarkModeBefore2004, ref enabled, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
