using Avalonia.Platform;
using LibVLCSharp.Avalonia;

namespace NoPlayer.App.Controls;

/// <summary>
/// A VideoView that also binds a player assigned before its native window existed. On Windows the pointer over the
/// picture reaches the app's window, so the video area takes clicks and the wheel as the rest of the window does.
/// </summary>
public sealed class PlayerVideoView : VideoView
{
    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        var handle = base.CreateNativeControlCore(parent);
        // LibVLCSharp.Avalonia 3.10.2 binds the player only when MediaPlayer changes.
        if (MediaPlayer is { } player)
        {
            MediaPlayer = null;
            MediaPlayer = player;
        }
        // Avalonia places this host in a holder window of the app's own thread.
        if (OperatingSystem.IsWindows() && parent.HandleDescriptor == "HWND")
            PointerPassThrough.Disable(parent.Handle);
        return handle;
    }
}
