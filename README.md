# NoPlayer

A minimal video player for Windows 10 and 11 (x64), built with .NET 10, Avalonia and LibVLC.
It plays local files. There are no accounts, telemetry or ads.

## Features

- Open files with **Open files…** (Ctrl+O), drag and drop, or the command line:
  `NoPlayer.exe "C:\Videos\movie.mkv"`. A dropped folder is queued in name order
  (Episode 2 before Episode 10).
- Play, pause, seek, volume, mute, and speed from 0.25× to 4×.
- Choose audio and subtitle tracks, or add a subtitle file (`.srt`, `.ass`, `.ssa`, `.vtt`, `.sub`, `.idx`, `.smi`).
- Playlist with previous and next; playback continues with the next file.
- Each file resumes where you stopped. Positions of the latest 200 files are stored on this computer in
  `%LOCALAPPDATA%\NoPlayer\history.json`.
- Full screen, where the controls hide while a video plays and return when the pointer moves in the
  window, and a mini player that stays on top of other windows.
- Frosted glass on Windows 11 with a hardware graphics adapter: the top row, control bar and playlist can show
  a blurred view of what is behind the window. It is on by default; turn it off in **Settings** (the
  gear in the control bar) or with G. The window stays opaque in full screen, in high contrast, with energy saver, in a
  remote session, when Windows transparency effects are off, and without a hardware graphics adapter.
- Three app icons: Simple (the default), Dot and Pixel. Choose one in **Settings** > **Advanced**; the window,
  the taskbar and the top row change at once, and the choice is kept for the next start. `NoPlayer.exe`
  and its shortcuts keep the Simple icon.

## Keyboard shortcuts

| Action | Keys |
| --- | --- |
| Play or pause | Space |
| Back or forward 5 seconds | Left / Right |
| Back or forward 30 seconds | Ctrl+Left / Ctrl+Right |
| Volume up or down | Up / Down |
| Mute | M |
| Slower or faster | [ / ] |
| Normal speed | = |
| Previous or next file | P / N, Page Up / Page Down |
| Next audio track | B |
| Next subtitle track | V |
| Full screen | F, F11 or Alt+Enter |
| Exit full screen | Esc |
| Mini player, always on top | T |
| Playlist | L |
| Frosted glass on or off | G |
| Open files | Ctrl+O |
| Keyboard shortcuts | F1 |

## Download

The latest release is v0.1.2 on the [Releases](https://github.com/ZhiningLiu1998/NoPlayer/releases)
page. It was published before the rename: download `ClearPlayer-0.1.2-win-x64.zip`, extract it and run
`ClearPlayer.exe`. .NET does not need to be installed. The package is not signed, so Windows SmartScreen
may ask for confirmation.

Packages named NoPlayer, from version 0.2.0, are built by the manually started Windows workflow
(see [Testing](#testing)) and kept as workflow artifacts for 3 days; none has been released yet.

Upgrading from LarryPlayer or ClearPlayer: while `%LOCALAPPDATA%\NoPlayer` has no `history.json` or
`settings.json` yet, NoPlayer reads that file from `%LOCALAPPDATA%\LarryPlayer`, or from
`%LOCALAPPDATA%\ClearPlayer` when that has none either, so resume positions and the frosted glass
choice carry over. It never changes or deletes the old files.

## Build from source

On Windows with PowerShell 7 and the .NET SDK version in `global.json`:

```powershell
./scripts/Build.ps1            # restore, build and run the tests
./scripts/Publish-Windows.ps1  # creates artifacts/NoPlayer-<version>-win-x64.zip
```

The interface follows the design standard shared with NoZip, described in
[docs/DESIGN.md](docs/DESIGN.md).

## Testing

Build and test locally first. The Windows workflow in `.github/workflows/windows.yml` runs only when it
is started by hand (`workflow_dispatch`), on a standard `windows-2025` runner; run it for a release
candidate after the local checks pass. A full run does the following:

1. `scripts/Build.ps1` builds the solution and runs the core tests, including LibVLC decoding of H.264,
   HEVC, VP9 and AV1 samples, and the UI tests, which drive the main window with a simulated player.
2. `scripts/Publish-Windows.ps1` creates the portable ZIP and checks that the bundled VLC files are complete
   and the license documents are included.
3. `scripts/Test-WindowsSmoke.ps1` extracts the ZIP and runs `NoPlayer.exe` on the Windows desktop with
   real keyboard, mouse and file-drag input. It checks that the video advances, pauses and resumes; that
   full screen hides the controls and brings them back when the pointer moves; that files dropped on the
   video and on the playlist open and queue; that an external subtitle can be turned off and on; and that
   the app closes with exit code 0.

The `smoke_scenario` input adds the `file-picker`, `design-review` or `frosted-glass` check after the
smoke test in the same build. With `package_run_id`, the workflow skips the build and runs only the
selected scenario on the package of that completed run. Packages, logs and screenshots are kept as
workflow artifacts for 3 days.

These checks do not cover hardware (GPU) decoding, sound from a physical audio device, high-DPI scaling
or multiple monitors. The runner has no hardware graphics adapter, so for frosted glass they only show
that the window stays opaque there; how it looks and what it costs on Windows 11 hardware are not
verified yet.

Not supported: HDR passthrough, DRM-protected media and network streams.

## License

NoPlayer is licensed under the GNU General Public License v3.0 or later; see [LICENSE](LICENSE).
Bundled components and their licenses are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
