namespace NoPlayer.Core.Tests;

public sealed class PlaybackTimingTests
{
    [Theory]
    [InlineData(-60_001)]
    [InlineData(60_001)]
    [InlineData(long.MinValue)]
    [InlineData(long.MaxValue)]
    public void InvalidTimingDoesNotChangePlayback(long value)
    {
        using var player = new VlcPlayerEngine(new FakePlaybackBackend());
        Assert.Throws<ArgumentOutOfRangeException>(() => player.SetAudioDelay(value));
        Assert.Throws<ArgumentOutOfRangeException>(() => player.SetSubtitleDelay(value));
        Assert.Equal(0, player.Snapshot.AudioDelayMs);
        Assert.Equal(0, player.Snapshot.SubtitleDelayMs);
    }

    [Fact]
    public void TimingRequiresAnOpenedFile()
    {
        using var player = new VlcPlayerEngine(new FakePlaybackBackend());
        Assert.Throws<InvalidOperationException>(() => player.SetAudioDelay(50));
        Assert.Throws<InvalidOperationException>(() => player.SetSubtitleDelay(-50));
    }

    [Theory]
    [InlineData(-60_000, 60_000)]
    [InlineData(50, -200)]
    [InlineData(0, 0)]
    public void TimingUsesSignedMillisecondsAndLeavesOtherControlsAlone(long audio, long subtitles)
    {
        using var files = new TestFiles();
        var backend = new FakePlaybackBackend();
        using var player = new VlcPlayerEngine(backend);
        player.Open(files.Write("movie.mp4"));
        player.SetVolume(24);
        player.SetMuted(true);
        player.SetRate(1.25f);
        player.Seek(5_000);
        player.SetAudioDelay(audio);
        player.SetSubtitleDelay(subtitles);
        Assert.Equal(audio, backend.State.AudioDelayMs);
        Assert.Equal(subtitles, backend.State.SubtitleDelayMs);
        Assert.Equal(audio, player.Snapshot.AudioDelayMs);
        Assert.Equal(subtitles, player.Snapshot.SubtitleDelayMs);
        Assert.Equal(24, player.Snapshot.Volume);
        Assert.True(player.Snapshot.IsMuted);
        Assert.Equal(1.25f, player.Snapshot.Rate);
        Assert.Equal(5_000, player.Snapshot.PositionMs);
    }

    [Fact]
    public async Task OpeningDefersTimingUntilTheNativeInputIsReady()
    {
        using var files = new TestFiles();
        var backend = new FakePlaybackBackend { DelaysAvailable = false };
        using var player = new VlcPlayerEngine(backend);
        player.Open(files.Write("movie.mp4"));
        player.SetAudioDelay(-150);
        player.SetSubtitleDelay(400);
        Assert.Equal(-150, player.Snapshot.AudioDelayMs);
        Assert.Equal(400, player.Snapshot.SubtitleDelayMs);
        Assert.Equal(0, backend.State.AudioDelayMs);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.StateChanged += (_, _) => changed.TrySetResult();
        backend.DelaysAvailable = true;
        backend.RaiseStateChanged();
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(-150, backend.State.AudioDelayMs);
        Assert.Equal(400, backend.State.SubtitleDelayMs);
    }

    [Fact]
    public void RepeatingAFileKeepsItsCorrectionButChangingFilesClearsIt()
    {
        using var files = new TestFiles();
        var first = files.Write("first.mp4");
        var backend = new FakePlaybackBackend();
        using var player = new VlcPlayerEngine(backend);
        player.Open(first);
        player.SetAudioDelay(250);
        player.SetSubtitleDelay(-500);
        player.Open(first);
        Assert.Equal(250, backend.State.AudioDelayMs);
        Assert.Equal(-500, backend.State.SubtitleDelayMs);
        Assert.Throws<FileNotFoundException>(() => player.Open(files.PathFor("missing.mp4")));
        Assert.Equal(250, player.Snapshot.AudioDelayMs);
        player.Open(files.Write("second.mp4"));
        Assert.Equal(0, player.Snapshot.AudioDelayMs);
        Assert.Equal(0, player.Snapshot.SubtitleDelayMs);
        Assert.Equal(0, backend.State.AudioDelayMs);
        Assert.Equal(0, backend.State.SubtitleDelayMs);
    }
}
