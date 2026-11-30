namespace ClearPlayer.Core.Tests;

public sealed class PlayerEngineTests
{
    [Fact]
    public void InitialControlsAreHarmlessAndTheNativePlayerIsExposed()
    {
        var backend = new FakePlaybackBackend();
        using var player = new VlcPlayerEngine(backend);
        Assert.Same(backend.NativePlayer, player.NativePlayer);
        Assert.Null(player.Snapshot.Path);
        Assert.False(player.Snapshot.IsPlaying);
        player.Play();
        player.Pause();
        player.Stop();
        Assert.Equal(0, backend.PlayCalls);
        Assert.Equal(0, backend.StopCalls);
        Assert.Throws<InvalidOperationException>(() => player.Seek(1_000));
    }

    [Fact]
    public void OpenStartsPlaybackAndTransportControlsUpdateState()
    {
        using var files = new TestFiles();
        var media = files.Write("movie.mp4");
        var backend = new FakePlaybackBackend();
        using var player = new VlcPlayerEngine(backend);
        player.Open(media);
        Assert.Equal(media, backend.OpenedPath);
        Assert.Equal(media, player.Snapshot.Path);
        Assert.True(player.Snapshot.IsPlaying);
        player.Pause();
        player.Pause();
        Assert.False(player.Snapshot.IsPlaying);
        player.Play();
        Assert.True(player.Snapshot.IsPlaying);
        player.Seek(15_000);
        player.Stop();
        Assert.False(player.Snapshot.IsPlaying);
        Assert.Equal(0, player.Snapshot.PositionMs);
        Assert.Equal(media, player.Snapshot.Path);
    }

    [Fact]
    public void InvalidOpenLeavesTheCurrentFilePlaying()
    {
        using var files = new TestFiles();
        var media = files.Write("movie.mp4");
        var backend = new FakePlaybackBackend();
        using var player = new VlcPlayerEngine(backend);
        player.Open(media);

        Assert.Throws<FileNotFoundException>(() => player.Open(files.PathFor("missing.mp4")));
        Assert.Throws<ArgumentException>(() => player.Open(files.Root));
        Assert.Throws<ArgumentException>(() => player.Open("https://example.com/movie.mp4"));
        Assert.Throws<ArgumentException>(() => player.Open("  "));
        Assert.Equal(media, player.Snapshot.Path);
        Assert.True(player.Snapshot.IsPlaying);
        Assert.Equal(0, backend.StopCalls);
    }

    [Fact]
    public void AudioAndSpeedSettingsSurviveChangingMedia()
    {
        using var files = new TestFiles();
        var backend = new FakePlaybackBackend();
        using var player = new VlcPlayerEngine(backend);
        player.SetVolume(37);
        player.SetMuted(true);
        player.SetRate(1.5f);
        player.Open(files.Write("first.mp4"));
        player.Open(files.Write("second.mp4"));
        Assert.Equal(37, backend.State.Volume);
        Assert.True(backend.State.IsMuted);
        Assert.Equal(1.5f, backend.State.Rate);
        Assert.Equal(37, player.Snapshot.Volume);
        Assert.Equal(1, backend.StopCalls);
    }

    [Fact]
    public async Task SettingsAreReappliedAfterTheNativeOutputStarts()
    {
        using var files = new TestFiles();
        var backend = new FakePlaybackBackend();
        using var player = new VlcPlayerEngine(backend);
        player.SetVolume(26);
        player.SetMuted(true);
        player.SetRate(1.5f);
        player.Open(files.Write("movie.mp4"));
        backend.State = backend.State with { Volume = -1, IsMuted = false };
        var opening = NewSignal();
        player.StateChanged += (_, _) => opening.TrySetResult();
        backend.RaiseStateChanged();
        await opening.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(-1, backend.State.Volume);
        backend.State = backend.State with { Volume = 100 };
        var ready = NewSignal();
        player.StateChanged += (_, _) => ready.TrySetResult();
        backend.RaiseStateChanged();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(26, backend.State.Volume);
        Assert.True(backend.State.IsMuted);
        Assert.Equal(1.5f, backend.State.Rate);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void InvalidVolumeIsRejected(int volume)
    {
        using var player = new VlcPlayerEngine(new FakePlaybackBackend());
        Assert.Throws<ArgumentOutOfRangeException>(() => player.SetVolume(volume));
        Assert.Equal(100, player.Snapshot.Volume);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(4.01f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void InvalidSpeedIsRejected(float rate)
    {
        using var player = new VlcPlayerEngine(new FakePlaybackBackend());
        Assert.Throws<ArgumentOutOfRangeException>(() => player.SetRate(rate));
        Assert.Equal(1f, player.Snapshot.Rate);
    }

    [Theory]
    [InlineData(0, 0.25f)]
    [InlineData(100, 4f)]
    public void ValidControlBoundariesAreAccepted(int volume, float rate)
    {
        var backend = new FakePlaybackBackend();
        using var player = new VlcPlayerEngine(backend);
        player.SetVolume(volume);
        player.SetRate(rate);
        Assert.Equal(volume, backend.State.Volume);
        Assert.Equal(rate, backend.State.Rate);
        Assert.Equal(volume, player.Snapshot.Volume);
        Assert.Equal(rate, player.Snapshot.Rate);
    }

    [Fact]
    public void SeekRejectsNegativeValuesAndClampsToTheMediaLength()
    {
        using var files = new TestFiles();
        var backend = new FakePlaybackBackend();
        using var player = new VlcPlayerEngine(backend);
        player.Open(files.Write("movie.mp4"));
        Assert.Throws<ArgumentOutOfRangeException>(() => player.Seek(-1));
        player.Seek(9_000);
        Assert.Equal(9_000, player.Snapshot.PositionMs);
        player.Seek(long.MaxValue);
        Assert.Equal(60_000, player.Snapshot.PositionMs);
        Assert.Equal([9_000L, 60_000L], backend.Seeks);
    }

    [Fact]
    public async Task ResumeSeekWaitsForTheMediaToBecomeSeekable()
    {
        using var files = new TestFiles();
        var backend = new FakePlaybackBackend { IsSeekable = false, State = new() };
        using var player = new VlcPlayerEngine(backend);
        player.Open(files.Write("movie.mp4"));
        player.Seek(90_000);
        Assert.Empty(backend.Seeks);
        Assert.Equal(90_000, player.Snapshot.PositionMs);
        var changed = NewSignal();
        player.StateChanged += (_, _) => changed.TrySetResult();
        backend.State = backend.State with { DurationMs = 60_000 };
        backend.IsSeekable = true;
        backend.RaiseStateChanged();
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([60_000L], backend.Seeks);
        Assert.Equal(60_000, player.Snapshot.PositionMs);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StopOrChangingMediaClearsAPendingResume(bool stop)
    {
        using var files = new TestFiles();
        var backend = new FakePlaybackBackend { IsSeekable = false };
        using var player = new VlcPlayerEngine(backend);
        player.Open(files.Write("first.mp4"));
        player.Seek(20_000);
        if (stop)
            player.Stop();
        else
            player.Open(files.Write("second.mp4"));
        var changed = NewSignal();
        player.StateChanged += (_, _) => changed.TrySetResult();
        backend.IsSeekable = true;
        backend.RaiseStateChanged();
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(backend.Seeks);
        Assert.Equal(0, player.Snapshot.PositionMs);
    }

    [Fact]
    public void AudioAndSubtitleSelectionUseTrackIdsAndValidateAvailability()
    {
        using var files = new TestFiles();
        var backend = new FakePlaybackBackend
        {
            State = new()
            {
                AudioTracks = [new(4, "English"), new(9, "Commentary")],
                SubtitleTracks = [new(2, "English")]
            }
        };
        using var player = new VlcPlayerEngine(backend);
        player.Open(files.Write("movie.mkv"));
        player.SetAudioTrack(9);
        player.SetSubtitleTrack(2);
        Assert.Equal(9, player.Snapshot.AudioTrackId);
        Assert.Equal(2, player.Snapshot.SubtitleTrackId);
        player.SetSubtitleTrack(-1);
        Assert.Equal(-1, player.Snapshot.SubtitleTrackId);
        Assert.Throws<ArgumentOutOfRangeException>(() => player.SetAudioTrack(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => player.SetSubtitleTrack(-2));
    }

    [Fact]
    public void SubtitleFilesAreValidatedAndPassedToTheNativeBackend()
    {
        using var files = new TestFiles();
        var subtitle = files.Write("字幕 #1.srt", "1\n00:00:00,000 --> 00:00:02,000\nHello\n");
        var backend = new FakePlaybackBackend();
        using var player = new VlcPlayerEngine(backend);
        Assert.Throws<InvalidOperationException>(() => player.AddSubtitle(subtitle));
        player.Open(files.Write("movie.mkv"));
        player.AddSubtitle(subtitle);
        Assert.Equal(subtitle, backend.SubtitlePath);
        Assert.Throws<FileNotFoundException>(() => player.AddSubtitle(files.PathFor("missing.srt")));
        Assert.Throws<ArgumentException>(() => player.AddSubtitle(files.Root));
    }

    [Fact]
    public async Task NativeErrorsRaiseActionableErrorsAndStopThePlayingState()
    {
        using var files = new TestFiles();
        var backend = new FakePlaybackBackend();
        using var player = new VlcPlayerEngine(backend);
        player.Open(files.Write("bad movie.mp4"));
        var failed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        player.Error += (_, error) => failed.TrySetResult(error);
        backend.RaiseError();
        var message = await failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("bad movie.mp4", message);
        Assert.Contains("unsupported", message);
        Assert.False(player.Snapshot.IsPlaying);
    }

    [Fact]
    public void SynchronousNativeFailuresAreReportedWithoutInventingSuccess()
    {
        using var files = new TestFiles();
        var backend = new FakePlaybackBackend { PlaySucceeds = false };
        using var player = new VlcPlayerEngine(backend);
        var errors = new List<string>();
        player.Error += (_, error) => errors.Add(error);
        player.Open(files.Write("movie.mp4"));
        Assert.False(player.Snapshot.IsPlaying);
        Assert.Single(errors);
        backend.ControlsSucceed = false;
        player.SetRate(2);
        Assert.Equal(1, player.Snapshot.Rate);
        player.AddSubtitle(files.Write("sub.srt"));
        player.SetAudioTrack(-1);
        player.SetSubtitleTrack(-1);
        Assert.Equal(5, errors.Count);
    }

    [Fact]
    public async Task NativeCallbacksReturnWithoutWaitingForThePlayerLockOrCallingUiSubscribers()
    {
        using var files = new TestFiles();
        var backend = new FakePlaybackBackend { WaitForStopCallback = true };
        using var player = new VlcPlayerEngine(backend);
        player.Open(files.Write("movie.mp4"));
        player.Stop();
        var changed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        player.StateChanged += (_, _) => changed.TrySetResult(backend.InsideCallback);
        backend.RaiseStateChanged();
        Assert.False(await changed.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void PlayAfterEndRestartsTheNativePlayer()
    {
        using var files = new TestFiles();
        var backend = new FakePlaybackBackend();
        using var player = new VlcPlayerEngine(backend);
        player.Open(files.Write("movie.mp4"));
        backend.HasEnded = true;
        backend.State = backend.State with { PositionMs = 60_000, IsPlaying = false };
        player.Play();
        Assert.Equal(1, backend.StopCalls);
        Assert.True(player.Snapshot.IsPlaying);
        Assert.Equal(0, player.Snapshot.PositionMs);
    }

    [Fact]
    public async Task ErrorsFromStoppingThePreviousFileCannotBeAttributedToTheNewFile()
    {
        using var files = new TestFiles();
        var backend = new FakePlaybackBackend { ErrorOnStop = true };
        using var player = new VlcPlayerEngine(backend);
        player.Open(files.Write("first.mp4"));
        var errors = new List<string>();
        player.Error += (_, error) => errors.Add(error);
        player.Open(files.Write("second.mp4"));
        var changed = NewSignal();
        player.StateChanged += (_, _) => changed.TrySetResult();
        backend.RaiseStateChanged();
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(errors);
        Assert.True(player.Snapshot.IsPlaying);
    }

    [Fact]
    public void DisposeIsIdempotentAndCommandsCannotUseReleasedNativeResources()
    {
        var backend = new FakePlaybackBackend();
        var player = new VlcPlayerEngine(backend);
        player.Dispose();
        player.Dispose();
        backend.RaiseStateChanged();
        Assert.Equal(1, backend.DisposeCalls);
        Assert.False(player.Snapshot.IsPlaying);
        Assert.Throws<ObjectDisposedException>(() => player.Play());
        Assert.Throws<ObjectDisposedException>(() => player.SetVolume(50));
        Assert.Throws<ObjectDisposedException>(() => _ = player.NativePlayer);
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
