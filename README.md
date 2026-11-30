# ClearPlayer

A minimal video player for Windows 10 and 11 (x64), built with .NET 10, Avalonia and LibVLC.
It plays local files. There are no accounts, telemetry or ads.

## Features

- Open files with **Open files…** (Ctrl+O), drag and drop, or the command line:
  `ClearPlayer.exe "C:\Videos\movie.mkv"`. A dropped folder is queued in name order
  (Episode 2 before Episode 10).
- Play, pause, seek, volume, mute, and speed from 0.25× to 4×.
- Choose audio and subtitle tracks, or add a subtitle file (`.srt`, `.ass`, `.ssa`, `.vtt`, `.sub`, `.idx`, `.smi`).
- Playlist with previous and next; playback continues with the next file.
- Each file resumes where you stopped. Positions of the latest 200 files are stored on this computer in
  `%LOCALAPPDATA%\ClearPlayer\history.json`.
- Full screen, where the controls hide while a video plays and return when the pointer moves in the
  window, and a mini player that stays on top of other windows.

## Keyboard shortcuts

| Action | Keys |
| --- | --- |
| Play or pause | Space |
| Back or forward 5 seconds | ← / → |
| Back or forward 30 seconds | Ctrl+← / Ctrl+→ |
| Volume up or down | ↑ / ↓ |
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
| Open files | Ctrl+O |
| Keyboard shortcuts | F1 |

## Download

Download `ClearPlayer-<version>-win-x64.zip` from the
[Releases](https://github.com/ZhiningLiu1998/ClearPlayer/releases) page, extract it and run
`ClearPlayer.exe`. .NET does not need to be installed. The package is not signed, so Windows SmartScreen
may ask for confirmation.

Each push to `main` also builds the same ZIP in the Windows workflow and keeps it, with test logs and
screenshots, as workflow artifacts for verification.

## Build from source

On Windows with PowerShell 7 and the .NET SDK version in `global.json`:

```powershell
./scripts/Build.ps1            # restore, build and run the tests
./scripts/Publish-Windows.ps1  # creates artifacts/ClearPlayer-0.1.1-win-x64.zip
```

## Testing

The Windows workflow in `.github/workflows/windows.yml` runs on every push to `main` and on demand:

1. `scripts/Build.ps1` builds the solution and runs the core tests, including LibVLC decoding of H.264,
   HEVC, VP9 and AV1 samples, and the UI tests, which drive the main window with a simulated player.
2. `scripts/Publish-Windows.ps1` creates the portable ZIP and checks that the bundled VLC files are complete
   and the license documents are included.
3. `scripts/Test-WindowsSmoke.ps1` extracts the ZIP and runs `ClearPlayer.exe` on the Windows desktop with
   real keyboard, mouse and file-drag input. It checks that the video advances, pauses and resumes; that
   full screen hides the controls and brings them back when the pointer moves; that files dropped on the
   video and on the playlist open and queue; that an external subtitle can be turned off and on; and that
   the app closes with exit code 0.

The results, logs and screenshots of each run are on the repository's Actions page.

These checks do not cover hardware (GPU) decoding, sound from a physical audio device, high-DPI scaling
or multiple monitors.

Not supported: HDR passthrough, DRM-protected media and network streams.

## License

ClearPlayer is licensed under the GNU General Public License v3.0 or later; see [LICENSE](LICENSE).
Bundled components and their licenses are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
