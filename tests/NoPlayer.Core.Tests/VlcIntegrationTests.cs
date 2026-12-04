using System.Diagnostics;
using System.Collections.Concurrent;
using LibVLCSharp.Shared;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace NoPlayer.Core.Tests;

[Trait("Category", "Native")]
public sealed class VlcIntegrationTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("hevc.mp4", "HEVC")]
    [InlineData("vp9.webm", "VP9")]
    [InlineData("av1.mkv", "AV1")]
    public async Task ModernCodecsDecodeVideoFrames(string fileName, string codec)
    {
        using var engine = CreateEngine();
        var native = Assert.IsType<MediaPlayer>(engine.NativePlayer);
        var errors = new ConcurrentQueue<string>();
        engine.Error += (_, message) => errors.Enqueue(message);
        engine.Open(Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName));
        using var media = native.Media;
        Assert.NotNull(media);
        await WaitFor(() => media.Statistics.DecodedVideo >= 3 && media.Statistics.DisplayedPictures > 0,
            $"{codec} did not decode and output video frames.",
            () => $"Decoded={media.Statistics.DecodedVideo}, displayed={media.Statistics.DisplayedPictures}, " +
                  $"state={native.State}, errors={string.Join("; ", errors)}");
        var statistics = media.Statistics;
        output.WriteLine($"{codec}: decoded={statistics.DecodedVideo}, displayed={statistics.DisplayedPictures}.");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task VideoDecodesAndSupportsTransportSettingsAndCleanRelease()
    {
        using var files = new TestFiles();
        var path = files.PathFor("video #1.mp4");
        File.Copy(VideoFixture, path);
        var audioChanges = new ConcurrentQueue<(float Volume, bool Muted)>();
        using var engine = CreateEngine((volume, muted) => audioChanges.Enqueue((volume, muted)));
        var native = Assert.IsType<MediaPlayer>(engine.NativePlayer);
        engine.Open(path);
        await WaitFor(() => engine.Snapshot.IsPlaying && engine.Snapshot.DurationMs > 23_000 &&
                            engine.Snapshot.PositionMs > 100, "Video did not begin playing.");
        using (var media = native.Media)
        {
            Assert.NotNull(media);
            await WaitFor(() => media.Statistics.DecodedVideo > 0, "VLC did not decode a video frame.");
            Assert.True(media.Statistics.DecodedVideo > 0);
        }

        engine.SetVolume(37);
        await WaitFor(() => audioChanges.LastOrDefault().Volume is >= 0.369f and <= 0.371f,
            "The native audio output did not receive the requested volume.");
        engine.SetMuted(true);
        engine.SetRate(1.5f);
        await WaitFor(() => audioChanges.LastOrDefault().Muted, "The native audio output did not mute.");
        Assert.Equal(37, engine.Snapshot.Volume);
        engine.SetMuted(false);
        await WaitFor(() => audioChanges.LastOrDefault() is { Volume: >= 0.369f and <= 0.371f, Muted: false },
            "Unmuting did not restore the native output volume.");
        Assert.InRange(native.Rate, 1.49f, 1.51f);

        engine.Pause();
        await WaitFor(() => native.State == VLCState.Paused && !engine.Snapshot.IsPlaying, "Pause did not take effect.");
        var pausedAt = native.Time;
        await Task.Delay(200);
        Assert.InRange(native.Time, pausedAt - 100, pausedAt + 100);

        engine.Seek(10_000);
        engine.Play();
        await WaitFor(() => engine.Snapshot.IsPlaying && engine.Snapshot.PositionMs >= 9_500,
            "Seeking and resuming did not take effect.");
        engine.Stop();
        Assert.False(engine.Snapshot.IsPlaying);
        Assert.Equal(0, engine.Snapshot.PositionMs);
        engine.Play();
        await WaitFor(() => engine.Snapshot.IsPlaying && engine.Snapshot.PositionMs < 5_000,
            "Stopped media did not restart from the beginning.");

        engine.Dispose();
        engine.Dispose();
        using var exclusiveFile = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusiveFile.CanRead);
    }

    [Fact]
    public async Task ChaptersExposeRealTitlesAndSeekWithoutLeakingIntoTheNextFile()
    {
        using var engine = CreateEngine();
        engine.Open(Path.Combine(AppContext.BaseDirectory, "Fixtures", "chapters.mkv"));
        await WaitFor(() => engine.Snapshot.IsPlaying && engine.Snapshot.Chapters.Count == 2,
            "VLC did not expose the two fixture chapters.");
        var chapters = engine.Snapshot.Chapters;
        Assert.Equal("Opening", chapters[0].Name);
        Assert.Equal("第二章", chapters[1].Name);
        Assert.Equal(8_000, chapters[1].PositionMs);
        engine.Seek(chapters[1].PositionMs);
        await WaitFor(() => engine.Snapshot.ChapterIndex == 1 && engine.Snapshot.PositionMs >= 7_750,
            "Selecting a chapter did not seek to its start.");
        Assert.Same(chapters, engine.Snapshot.Chapters);
        engine.Open(VideoFixture);
        await WaitFor(() => engine.Snapshot.IsPlaying, "The next video did not start.");
        Assert.Empty(engine.Snapshot.Chapters);
        Assert.Equal(-1, engine.Snapshot.ChapterIndex);
    }

    [Fact]
    public async Task AudioAndSubtitleTimingReachVlcInMicroseconds()
    {
        using var files = new TestFiles();
        using var engine = CreateEngine();
        var native = Assert.IsType<MediaPlayer>(engine.NativePlayer);
        engine.Open(VideoFixture);
        engine.SetAudioDelay(-150);
        engine.SetSubtitleDelay(250);
        await WaitFor(() => native.AudioDelay == -150_000 && native.SpuDelay == 250_000,
            "The requested millisecond corrections did not reach VLC.");
        Assert.Equal(-150, engine.Snapshot.AudioDelayMs);
        Assert.Equal(250, engine.Snapshot.SubtitleDelayMs);
        engine.Open(files.Wave("another.wav", seconds: 12));
        await WaitFor(() => engine.Snapshot.IsPlaying && native.AudioDelay == 0 && native.SpuDelay == 0,
            "Changing media did not clear the timing corrections.");
    }

    [Fact]
    public async Task AudioTracksAndExternalSubtitlesAreActuallySelected()
    {
        using var files = new TestFiles();
        var subtitle = files.Write("字幕 #1.srt", "1\n00:00:00,000 --> 00:00:20,000\nNoPlayer subtitle test\n");
        using var engine = CreateEngine();
        engine.Open(VideoFixture);
        await WaitFor(() => engine.Snapshot.IsPlaying && engine.Snapshot.AudioTracks.Any(track => track.Id >= 0),
            "Audio tracks did not become available.");
        var audioId = engine.Snapshot.AudioTracks.First(track => track.Id >= 0).Id;
        engine.SetAudioTrack(-1);
        await WaitFor(() => engine.Snapshot.AudioTrackId == -1, "Audio did not turn off.");
        engine.SetAudioTrack(audioId);
        await WaitFor(() => engine.Snapshot.AudioTrackId == audioId, "Audio did not turn back on.");

        engine.AddSubtitle(subtitle);
        await WaitFor(() => engine.Snapshot.SubtitleTracks.Any(track => track.Id >= 0),
            "The external subtitle did not load.");
        var subtitleId = engine.Snapshot.SubtitleTracks.First(track => track.Id >= 0).Id;
        engine.SetSubtitleTrack(subtitleId);
        await WaitFor(() => engine.Snapshot.SubtitleTrackId == subtitleId, "The subtitle was not selected.");
        engine.SetSubtitleTrack(-1);
        await WaitFor(() => engine.Snapshot.SubtitleTrackId == -1, "Subtitles did not turn off.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReenablingSubtitleRendersTheActiveCueWithoutMovingPlayback(bool paused)
    {
        using var files = new TestFiles();
        var subtitle = files.Write("long cue.srt",
            "1\n00:00:00,000 --> 00:00:59,000\nLARRYPLAYER SUBTITLE\n");
        using var video = new RenderedVideo();
        using var engine = new VlcPlayerEngine(new VlcPlaybackBackend("--quiet"));
        var native = Assert.IsType<MediaPlayer>(engine.NativePlayer);
        native.EnableHardwareDecoding = false;
        video.Attach(native);
        engine.Open(Path.Combine(AppContext.BaseDirectory, "Fixtures", "subtitle-background.mp4"));
        await WaitFor(() => video.FrameCount >= 3 && native.Time >= 1_000,
            "The subtitle background did not produce video frames.");
        Assert.Equal(0, video.BrightPixels);
        engine.AddSubtitle(subtitle);
        await WaitFor(() => video.BrightPixels >= 30 && engine.Snapshot.SubtitleTrackId >= 0,
            "The first subtitle selection did not render the caption.",
            () => $"Frames={video.FrameCount}, bright pixels={video.BrightPixels}, subtitle={native.Spu}");
        var subtitleId = native.Spu;
        output.WriteLine($"Initially visible: {video.BrightPixels} bright pixels.");

        engine.SetSubtitleTrack(-1);
        await WaitFor(() => native.Spu == -1 && video.BrightPixels == 0,
            "Turning subtitles off did not remove the caption from the video.");
        if (paused)
        {
            engine.Pause();
            await WaitFor(() => native.State == VLCState.Paused, "Playback did not pause.");
        }
        var position = native.Time;
        var elapsed = Stopwatch.StartNew();
        engine.SetSubtitleTrack(subtitleId);
        await WaitFor(() => native.Spu == subtitleId && video.BrightPixels >= 30,
            "Re-enabling the selected subtitle did not render the active caption.",
            () => $"Paused={paused}, subtitle={native.Spu}, frames={video.FrameCount}, " +
                  $"bright pixels={video.BrightPixels}, position={native.Time}");
        Assert.Equal(paused, native.State == VLCState.Paused);
        Assert.InRange(native.Time, position - 250, position + (paused ? 250 : elapsed.ElapsedMilliseconds + 500));
        output.WriteLine($"Re-enabled (paused={paused}): {video.BrightPixels} bright pixels; " +
                         $"position {position} -> {native.Time} ms.");
    }

    [Fact]
    public async Task ImmediateResumeSeekWorksAndSwitchingFilesResetsPositionAndDuration()
    {
        using var files = new TestFiles();
        var wave = files.Wave("tone.wav", seconds: 12);
        var audioChanges = new ConcurrentQueue<(float Volume, bool Muted)>();
        using var engine = CreateEngine((volume, muted) => audioChanges.Enqueue((volume, muted)));
        var native = Assert.IsType<MediaPlayer>(engine.NativePlayer);
        engine.SetVolume(26);
        engine.SetMuted(true);
        engine.SetRate(1.5f);
        engine.Open(VideoFixture);
        engine.Seek(10_000);
        await WaitFor(() => engine.Snapshot.IsPlaying && engine.Snapshot.PositionMs >= 9_500,
            "The resume seek was not applied after opening.");
        audioChanges.Clear();
        engine.Open(wave);
        await WaitFor(() => engine.Snapshot.IsPlaying && engine.Snapshot.DurationMs == 12_000 &&
                            engine.Snapshot.PositionMs is > 0 and < 4_000,
            "Switching from video to WAV did not reset the playback state.");
        Assert.DoesNotContain(engine.Snapshot.SubtitleTracks, track => track.Id >= 0);
        await WaitFor(() => audioChanges.LastOrDefault() is { Volume: >= 0.259f and <= 0.261f, Muted: true },
            "Volume and mute settings did not survive switching media.",
            () => $"Native output changes: {string.Join("; ", audioChanges)}; current state: {engine.Snapshot}");
        engine.SetMuted(false);
        await WaitFor(() => audioChanges.LastOrDefault() is { Volume: >= 0.259f and <= 0.261f, Muted: false },
            "Unmuting after switching media did not restore the selected volume.");
        Assert.InRange(native.Rate, 1.49f, 1.51f);
    }

    [Fact]
    public async Task EndOfMediaIsReportedAndPlayCanRestartIt()
    {
        using var files = new TestFiles();
        var wave = files.Wave("short.wav", seconds: 1);
        using var engine = CreateEngine();
        engine.Open(wave);
        await WaitFor(() => !engine.Snapshot.IsPlaying && engine.Snapshot.DurationMs == 1_000 &&
                            engine.Snapshot.PositionMs == 1_000, "End of media was not reported.");
        engine.Play();
        await WaitFor(() => engine.Snapshot.IsPlaying && engine.Snapshot.PositionMs < 1_000,
            "Playback did not restart after reaching the end.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("This is not a media file.")]
    public async Task CorruptMediaRaisesAnErrorAndAValidFileCanStillBeOpened(string contents)
    {
        using var files = new TestFiles();
        var badFile = files.Write("damaged.mp4", contents);
        using var engine = CreateEngine();
        var native = (MediaPlayer)engine.NativePlayer;
        var events = new ConcurrentQueue<string>();
        native.Opening += (_, _) => events.Enqueue("Opening");
        native.Playing += (_, _) => events.Enqueue("Playing");
        native.EncounteredError += (_, _) => events.Enqueue("Error");
        native.EndReached += (_, _) => events.Enqueue("End");
        native.Stopped += (_, _) => events.Enqueue("Stopped");
        var error = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.Error += (_, message) => error.TrySetResult(message);
        engine.Open(badFile);
        string failure;
        try
        {
            failure = await error.Task.WaitAsync(TimeSpan.FromSeconds(15));
        }
        catch (TimeoutException)
        {
            throw new XunitException($"No error: native state={native.State}; snapshot={engine.Snapshot}; " +
                $"video tracks={native.VideoTrackCount}; audio tracks={native.AudioTrackCount}; " +
                $"events={string.Join(',', events)}");
        }
        Assert.Contains("damaged.mp4", failure);
        Assert.False(engine.Snapshot.IsPlaying);
        engine.Open(VideoFixture);
        await WaitFor(() => engine.Snapshot.IsPlaying && engine.Snapshot.PositionMs > 100,
            "Valid playback did not recover after a corrupt file.");
    }

    private static string VideoFixture => Path.Combine(AppContext.BaseDirectory, "Fixtures", "playback.mp4");

    private static VlcPlayerEngine CreateEngine(Action<float, bool>? volumeChanged = null)
    {
        var engine = new VlcPlayerEngine(new VlcPlaybackBackend("--vout=dummy", "--quiet"));
        var native = (MediaPlayer)engine.NativePlayer;
        native.SetAudioCallbacks((_, _, _, _) => { }, null, null, null, null);
        native.SetAudioFormat("S16N", 8_000, 1);
        native.SetVolumeCallback((_, volume, muted) => volumeChanged?.Invoke(volume, muted));
        return engine;
    }

    private static async Task WaitFor(Func<bool> condition, string failure, Func<string>? diagnostics = null)
    {
        var watch = Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < TimeSpan.FromSeconds(15))
            await Task.Delay(25);
        Assert.True(condition(), diagnostics is null ? failure : $"{failure} {diagnostics()}");
    }
}
