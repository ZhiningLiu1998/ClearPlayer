# Third-party notices

LarryPlayer is licensed under GPL-3.0-or-later. The Windows package includes the components below,
unmodified, as published on NuGet. Full license texts are in the [`licenses`](licenses) folder of this
repository and of the Windows package.

| Component | Version | License | Source | License text |
| --- | --- | --- | --- | --- |
| LibVLC: `libvlc.dll`, `libvlccore.dll` and plugins, from the VideoLAN.LibVLC.Windows package | 3.0.24 | LGPL-2.1-or-later; some plugins GPL-2.0-or-later | [VLC](https://code.videolan.org/videolan/vlc), [package](https://code.videolan.org/videolan/libvlc-nuget) | `licenses/LibVLC-LGPL-2.1.txt`, `licenses/LibVLC-GPL-2.0.txt` |
| LibVLCSharp, LibVLCSharp.Avalonia | 3.10.2 | LGPL-2.1-or-later | [LibVLCSharp](https://code.videolan.org/videolan/LibVLCSharp/-/tree/3.10.2) | `licenses/LibVLC-LGPL-2.1.txt` |
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.Skia, Avalonia.Win32, Avalonia.X11, Avalonia.FreeDesktop, Avalonia.Native, Avalonia.Remote.Protocol | 11.3.23 | MIT | [Avalonia](https://github.com/AvaloniaUI/Avalonia) | `licenses/Avalonia.txt` |
| ANGLE, from Avalonia.Angle.Windows.Natives | 2.1.25547.20250602 | BSD-3-Clause | [AvaloniaUI/angle](https://github.com/AvaloniaUI/angle) | `licenses/ANGLE.txt` |
| SkiaSharp and its native Skia library | 2.88.9 | MIT; native code under the notices listed in the third-party file | [SkiaSharp](https://github.com/mono/SkiaSharp) | `licenses/SkiaSharp.txt`, `licenses/SkiaSharp-ThirdParty.txt` |
| HarfBuzzSharp and its native HarfBuzz library | 8.3.1.1 | MIT; native code under the notices listed in the third-party file | [SkiaSharp](https://github.com/mono/SkiaSharp) | `licenses/HarfBuzzSharp.txt`, `licenses/HarfBuzzSharp-ThirdParty.txt` |
| MicroCom.Runtime | 0.11.0 | MIT | [MicroCom](https://github.com/kekekeks/MicroCom) | `licenses/MicroCom.txt` |
| Tmds.DBus.Protocol | 0.21.3 | MIT | [Tmds.DBus](https://github.com/tmds/Tmds.DBus) | `licenses/Tmds.DBus.txt` |
| .NET runtime, included by the self-contained build | 10.0 | MIT; bundled components under the notices listed in the third-party file | [dotnet/runtime](https://github.com/dotnet/runtime) | `licenses/dotnet-runtime/LICENSE.TXT`, `licenses/dotnet-runtime/THIRD-PARTY-NOTICES.TXT` (copied into the Windows package from the .NET runtime pack) |

The LarryPlayer icon and interface artwork are original to this project and covered by its license.

## LibVLC and LibVLCSharp

LarryPlayer uses LibVLC and LibVLCSharp without changes.

- **LibVLC source.** The bundled `libvlccore.dll` reports VLC 3.0.24, built from VLC Git revision
  `6de05adcba`. The matching source is the [VLC 3.0.24 release](https://download.videolan.org/pub/videolan/vlc/3.0.24/)
  and the [VLC repository](https://code.videolan.org/videolan/vlc/-/tree/6de05adcba). Libraries built into the
  VLC plugins, such as FFmpeg, come from VLC's `contrib` tree in the same source, which also holds their
  licenses. The NuGet packaging is maintained at
  [videolan/libvlc-nuget](https://code.videolan.org/videolan/libvlc-nuget).
- **LibVLCSharp source.** [LibVLCSharp 3.10.2](https://code.videolan.org/videolan/LibVLCSharp/-/tree/3.10.2),
  commit `3082c09ca955131c705fc4767fde03e9c4a14999`.
- **Replacing the libraries.** LarryPlayer loads LibVLC at run time from `libvlc\win-x64\` next to
  `LarryPlayer.exe`. You can replace `libvlc.dll`, `libvlccore.dll` and the `plugins` folder with another
  compatible VLC 3.0 build, and `LibVLCSharp.dll` or `LibVLCSharp.Avalonia.dll` with compatible
  LibVLCSharp 3.x builds, without rebuilding LarryPlayer.

## LarryPlayer source

The source for a LarryPlayer package is this repository at the commit the package was built from,
available at [github.com/ZhiningLiu1998/LarryPlayer](https://github.com/ZhiningLiu1998/LarryPlayer).
