using System.Runtime.InteropServices;
using LibVLCSharp.Shared;

namespace ClearPlayer.Core.Tests;

/// <summary>Reads composed video pixels, including subtitles, without a desktop or GPU.</summary>
internal sealed class RenderedVideo : IDisposable
{
    private const int Width = 320;
    private const int Height = 180;
    private const int Pitch = Width * 4;
    private readonly IntPtr _allocation = Marshal.AllocHGlobal(Pitch * Height + 31);
    private readonly byte[] _pixels = new byte[Pitch * Height];
    private int _frameCount;
    private int _brightPixels;

    internal int FrameCount => Volatile.Read(ref _frameCount);
    internal int BrightPixels => Volatile.Read(ref _brightPixels);

    internal void Attach(MediaPlayer player)
    {
        var alignedBuffer = new IntPtr((_allocation.ToInt64() + 31) & ~31L);
        player.SetVideoFormat("RV32", Width, Height, Pitch);
        player.SetVideoCallbacks((_, planes) =>
        {
            Marshal.WriteIntPtr(planes, alignedBuffer);
            return IntPtr.Zero;
        }, null, (_, _) =>
        {
            Marshal.Copy(alignedBuffer, _pixels, 0, _pixels.Length);
            var brightPixels = 0;
            for (var offset = Pitch * (Height / 2); offset < _pixels.Length; offset += 4)
            {
                if (_pixels[offset] > 200 && _pixels[offset + 1] > 200 && _pixels[offset + 2] > 200)
                    brightPixels++;
            }
            Volatile.Write(ref _brightPixels, brightPixels);
            Interlocked.Increment(ref _frameCount);
        });
    }

    // The owning test disposes its player first, stopping all native callbacks.
    public void Dispose() => Marshal.FreeHGlobal(_allocation);
}
