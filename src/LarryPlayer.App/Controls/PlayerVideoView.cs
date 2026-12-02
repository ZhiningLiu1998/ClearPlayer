using Avalonia.Platform;
using LibVLCSharp.Avalonia;

namespace LarryPlayer.App.Controls;

/// <summary>A VideoView that also binds a player assigned before its native window existed.</summary>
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
        return handle;
    }
}
