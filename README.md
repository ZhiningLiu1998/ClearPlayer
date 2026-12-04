# NoPlayer

A minimal video player for Windows 10 and 11 (x64), built with .NET 10, Avalonia and LibVLC.
It plays local files. There are no accounts, telemetry or ads.

## Features

- Open files with **Open files…** (Ctrl+O), drag and drop, or the command line:
  `NoPlayer.exe "C:\Videos\movie.mkv"`. A dropped folder is queued in name order
  (Episode 2 before Episode 10).
- Play, pause, seek, volume, mute, and speed from 0.25× to 4×. Double-click the video for full screen, or turn
  the mouse wheel over it to change the volume. Volume and mute are kept for the next start.
- Choose audio and subtitle tracks, or add a subtitle file (`.srt`, `.ass`, `.ssa`, `.vtt`, `.sub`, `.idx`, `.smi`).
  **Adjust sync…** in the same menu moves subtitles or audio earlier or later in steps of 50 ms, up to 60 seconds;
  a new file starts at 0. Files with chapters list them in that menu under **Chapters**.
- Playlist with previous and next; playback continues with the next file. Shuffle and repeat (off, all or one)
  are at the top of the playlist and are kept for the next start; shuffle changes the playing order, not the list.
- Each file resumes where you stopped. Positions of the latest 200 files are stored on this computer in
  `%LOCALAPPDATA%\NoPlayer\history.json`.
- Full screen, where the controls hide while a video plays and return when the pointer moves in the
  window, and a mini player that stays on top of other windows.
- Glass on Windows 11 with a hardware graphics adapter: the top row, control bar and playlist can show
  a blurred view of what is behind the window. In **Settings** (the gear in the control bar), **Glass** is
  Frosted (the default) or Liquid, where the control bar and playlist float as rounded panes and the rest
  stays solid, and **Strength** runs from Off (0) to 100, the default. G turns the glass off and back on.
  An earlier choice to turn it off, or a saved strength, is kept. Full screen is always solid. In high
  contrast, with energy saver, in a remote session, when Windows transparency effects are off, and without
  a hardware graphics adapter, the window stays solid, Strength is disabled and Settings says why.
- Three app icons: Simple (the default), Dot and Pixel. Choose one in **Settings** > **Advanced**; the window,
  the taskbar and the top row change at once, and the choice is kept for the next start. `NoPlayer.exe`
  and its shortcuts keep the Simple icon.
- Updates in **Settings** > **Updates**, which shows the version. NoPlayer never checks by itself: **Check for
  updates** looks for a newer release on GitHub, and **Download** fetches it in the background while playback
  continues, then verifies its size and SHA-256 checksum. Nothing changes until you choose **Restart to update**:
  NoPlayer saves your place and closes, a separate helper replaces the program files in its folder and starts it
  again, and **Updates** shows the result. The folder must be writable.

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
| Repeat off, all or one | R |
| Shuffle on or off | S |
| Next audio track | B |
| Next subtitle track | V |
| Subtitles earlier or later | Z / X |
| Audio earlier or later | Shift+Z / Shift+X |
| Full screen | F, F11 or Alt+Enter |
| Exit full screen | Esc |
| Mini player, always on top | T |
| Playlist | L |
| Glass off or on | G |
| Open files | Ctrl+O |
| Keyboard shortcuts | F1 |

## Download

Download `NoPlayer-<version>-win-x64.zip` from the
[Releases](https://github.com/ZhiningLiu1998/NoPlayer/releases) page, extract it and run `NoPlayer.exe`.
.NET does not need to be installed. The package is not signed, so Windows SmartScreen may ask for
confirmation. Later versions can be installed from **Settings** > **Updates**.

Upgrading from LarryPlayer or ClearPlayer: while `%LOCALAPPDATA%\NoPlayer` has no `history.json` or
`settings.json` yet, NoPlayer reads that file from `%LOCALAPPDATA%\LarryPlayer`, or from
`%LOCALAPPDATA%\ClearPlayer` when that has none either, so resume positions and the glass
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

All checks run locally; there is no CI workflow.

1. `scripts/Build.ps1` builds the solution and runs the core tests, including LibVLC decoding of H.264,
   HEVC, VP9 and AV1 samples and the update service (release selection, download limits and package
   verification), and the UI tests, which drive the main window and the Updates window with a simulated
   player and update service.
2. `scripts/Publish-Windows.ps1` creates the portable ZIP with its update manifest and checks that the
   bundled VLC files are complete and the license documents are included.
3. `scripts/Test-WindowsSmoke.ps1 -PackagePath <zip>` extracts the ZIP and runs `NoPlayer.exe` with real
   keyboard, mouse and file-drag input. It checks that the video advances, pauses and resumes; that full
   screen hides the controls and brings them back when the pointer moves; that files dropped on the video
   and on the playlist open and queue; that an external subtitle can be turned off and on; and that the app
   closes with exit code 0. `-Scenario file-picker`, `design-review` or `frosted-glass` runs that check
   instead. The script uses the keyboard and mouse, so run it in a virtual machine or on a desktop that is
   not in use.
4. `tests/UpdateInstaller.Tests.ps1` runs the update helper on Windows against a test app: an update that
   succeeds, a tampered package, an update that is not confirmed, a locked file, a folder collision and a
   cancellation.

These checks do not cover hardware (GPU) decoding, sound from a physical audio device, high-DPI scaling
or multiple monitors. Without a hardware graphics adapter they only show that the frosted glass stays off;
how it looks and what it costs on Windows 11 hardware are not verified yet.

Not supported: HDR passthrough, DRM-protected media and network streams.

## License

NoPlayer is licensed under the GNU General Public License v3.0 or later; see [LICENSE](LICENSE).
Bundled components and their licenses are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
