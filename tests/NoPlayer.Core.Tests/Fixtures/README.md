# Media fixtures

## Modern codecs

These original FFmpeg `testsrc2` clips contain 16 frames at 96×64, 8 fps,
with 8-bit YUV 4:2:0 video and no audio. They exercise HEVC in MP4, VP9 in
WebM, and AV1 in Matroska. No third-party media is included.

Run these commands from the repository root with FFmpeg built with
`libx265`, `libvpx-vp9`, and `libaom-av1`. Each encoder is configured for two
threads; the x265 worker pool is disabled. Add `-y` to overwrite existing clips.

```sh
ffmpeg -hide_banner -loglevel error -f lavfi -i testsrc2=size=96x64:rate=8 \
  -t 2 -an -pix_fmt yuv420p -filter_threads 2 -c:v libx265 -threads 2 \
  -preset ultrafast -crf 38 \
  -x265-params pools=none:frame-threads=2:wpp=0:log-level=error \
  -tag:v hvc1 -movflags +faststart tests/NoPlayer.Core.Tests/Fixtures/hevc.mp4

ffmpeg -hide_banner -loglevel error -f lavfi -i testsrc2=size=96x64:rate=8 \
  -t 2 -an -pix_fmt yuv420p -filter_threads 2 -c:v libvpx-vp9 -threads 2 \
  -row-mt 1 -tile-columns 0 -deadline realtime -cpu-used 8 -b:v 0 -crf 40 \
  tests/NoPlayer.Core.Tests/Fixtures/vp9.webm

ffmpeg -hide_banner -loglevel error -f lavfi -i testsrc2=size=96x64:rate=8 \
  -t 2 -an -pix_fmt yuv420p -filter_threads 2 -c:v libaom-av1 -threads 2 \
  -row-mt 1 -cpu-used 8 -lag-in-frames 0 -b:v 0 -crf 42 \
  tests/NoPlayer.Core.Tests/Fixtures/av1.mkv
```

`VlcIntegrationTests.ModernCodecsDecodeVideoFrames` has no platform skip and
is included in the Windows test suite. It requires at least three decoded
frames and a positive video output frame count from LibVLC's media statistics,
using a dummy video output. It does not test a physical display, hardware
decoding, HDR, or every profile of these codecs.

## Subtitle rendering

`subtitle-background.mp4` is an original 60-second, 320×180 black video at
10 fps with no audio. The subtitle regression test adds a single SRT cue
from 0 to 59 seconds, then inspects composed video pixels before and after
turning the track off and on. The black background makes caption pixels
distinguishable from the video without relying on the selected track ID.

```sh
ffmpeg -hide_banner -loglevel error -f lavfi -i color=black:size=320x180:rate=10 \
  -t 60 -an -pix_fmt yuv420p -filter_threads 2 -c:v libx264 -threads 2 \
  -preset ultrafast -profile:v baseline -crf 35 -g 10 -keyint_min 10 \
  -sc_threshold 0 -movflags +faststart \
  tests/NoPlayer.Core.Tests/Fixtures/subtitle-background.mp4
```

## Chapters

`chapters.mkv` is the original `playback.mp4` from
[`NoPlayer.App.Tests/Fixtures`](../../NoPlayer.App.Tests/Fixtures/README.md), copied into Matroska without
re-encoding, with the two chapters in `chapters.ffmetadata`: “Opening” from 0 to 8 seconds and “第二章”
from 8 to 24 seconds. The second title is not ASCII, so the test sees whether titles reach the player intact.

`VlcIntegrationTests.ChaptersExposeRealTitlesAndSeekWithoutLeakingIntoTheNextFile` plays the file through
LibVLC and requires both titles and the second chapter's start at 8 seconds. Seeking to that start must make
the second chapter current, and the next file opened must report no chapters. Other containers, nested
chapters and chapter editions are not covered.

Regenerate it from the repository root:

```sh
ffmpeg -hide_banner -loglevel error -i tests/NoPlayer.App.Tests/Fixtures/playback.mp4 \
  -f ffmetadata -i tests/NoPlayer.Core.Tests/Fixtures/chapters.ffmetadata \
  -map_metadata 1 -map_chapters 1 -c copy -threads 1 \
  tests/NoPlayer.Core.Tests/Fixtures/chapters.mkv
```
