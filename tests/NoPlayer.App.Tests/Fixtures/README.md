`playback.mp4` is a 24-second synthetic H.264/AAC fixture generated for this
project. The audio track is silent. It contains no third-party footage.

Regenerate it with FFmpeg:

```sh
ffmpeg -f lavfi -i testsrc2=size=320x180:rate=12 \
  -f lavfi -i anullsrc=channel_layout=stereo:sample_rate=44100 \
  -t 24 -c:v libx264 -profile:v baseline -pix_fmt yuv420p -crf 32 \
  -preset medium -c:a aac -b:a 32k -movflags +faststart \
  -metadata title="ClearPlayer generated smoke fixture" playback.mp4
```

The Windows desktop smoke test uses two 600-second copies instead, so that a slow local virtual machine
has time to start the window and its UI Automation tree before a video ends. `smoke-playback.mp4` repeats
the video of `playback.mp4`, and `smoke-subtitle-background.mp4` repeats the 60-second black video in
[`NoPlayer.Core.Tests/Fixtures`](../../NoPlayer.Core.Tests/Fixtures/README.md). Both are H.264 at 320×180
without audio; the video stream is copied, not re-encoded. `playback.mp4` and the Core clip are unchanged.
Run these commands from the repository root. `-n` leaves an existing file untouched, so delete it first to
regenerate it.

```sh
ffmpeg -hide_banner -loglevel error -nostdin -n -stream_loop 24 \
  -i tests/NoPlayer.App.Tests/Fixtures/playback.mp4 -map 0:v:0 -c:v copy -an -t 600 \
  -movflags +faststart -metadata 'title=NoPlayer generated desktop smoke fixture' \
  tests/NoPlayer.App.Tests/Fixtures/smoke-playback.mp4

ffmpeg -hide_banner -loglevel error -nostdin -n -stream_loop 9 \
  -i tests/NoPlayer.Core.Tests/Fixtures/subtitle-background.mp4 -map 0:v:0 -c:v copy -an -t 600 \
  -movflags +faststart -metadata 'title=NoPlayer generated desktop smoke fixture' \
  tests/NoPlayer.App.Tests/Fixtures/smoke-subtitle-background.mp4
```

The Windows subtitle check plays `smoke-subtitle-background.mp4`. Its plain background lets the desktop
test distinguish actual subtitle text from the video picture.

The Windows smoke test extracts the portable ZIP into a temporary directory,
opens `smoke-playback.mp4` in the executable, and checks changing video pixels. It pauses
and resumes through both the accessible playback button and real keyboard input
after clicking the native video surface. It also verifies full-screen controls
hide and return after actual pointer movement, then leaves full screen.

Real mouse input over the native video follows. From volume 40, one wheel notch up must give 45 and one
notch down 40 again. A double-click at the window's horizontal center, and one 14 pixels inside its left
edge, both at 40% of its height, must each enter full screen, and a second double-click on the full-screen
video must restore the normal window.

Separate task-owned Windows Forms windows provide an ordinary file-drop
receiver and an OLE file-drag source. Actual mouse input drags generated files
to that control receiver, the native video area, and the playlist. Assertions
check the received path, changing video frames, appended queue contents, and
the newly selected external subtitle in the accessible track menu. A single
0–599 second cue must appear in the actual video, disappear after selecting
Off, and return after selecting the same track without a seek. Cropped images
and bright-pixel counts are retained. Restored text may translate by at most
12 horizontal and 4 vertical pixels, with at most 4 pixels of width or height
change. After alignment, at least 90% of each image's bright samples must
match the other image within the original 2-pixel rasterization tolerance.
Track selection alone cannot pass this check. The test
does not invoke the application's drop handler directly. A failed control
receiver records application dragging as unverified and fails the smoke test.

`subtitle-pixels.json` retains samples from the visible and restored caption
screenshots of Windows run `46348970512`, plus a synthetic wrong caption
fitted to the same bounds. Samples use a 2-pixel grid and RGB channels of at
least 220. `scripts/Test-SubtitleComparison.ps1` checks those frames, missing
text, missing words, mirrored text, and excessive movement or size changes.
This comparison regression runs before each Windows desktop smoke test.

The application must close normally with exit code zero. The extracted package
is removed after the processes have exited; input records, screenshots, process
logs, and structured results remain in the validation artifact.
