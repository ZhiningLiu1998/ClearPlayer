using NoPlayer.Core;

namespace NoPlayer.App.Tests;

internal sealed class FakePlayerEngine : IPlayerEngine
{
    public object NativePlayer { get; } = new();
    public PlayerSnapshot Snapshot { get; private set; } = new();
    public List<string> OpenedPaths { get; } = [];
    public List<long> SeekPositions { get; } = [];
    public List<string> SubtitlePaths { get; } = [];
    public int PlayCalls { get; private set; }
    public int PauseCalls { get; private set; }
    public int StopCalls { get; private set; }
    public int DisposeCalls { get; private set; }
    public Exception? OpenException { get; set; }
    public event EventHandler? StateChanged;
    public event EventHandler<string>? Error;

    public void Open(string path)
    {
        if (OpenException is not null)
            throw OpenException;
        OpenedPaths.Add(path);
        Update(Snapshot with
        {
            Path = path,
            IsPlaying = true,
            PositionMs = 0,
            AudioDelayMs = Snapshot.Path == path ? Snapshot.AudioDelayMs : 0,
            SubtitleDelayMs = Snapshot.Path == path ? Snapshot.SubtitleDelayMs : 0,
            Chapters = [],
            ChapterIndex = -1,
            DurationMs = 120_000,
            AudioTracks = [new(-1, "Off"), new(1, "English"), new(2, "Commentary")],
            SubtitleTracks = [new(-1, "Off"), new(3, "English")],
            AudioTrackId = 1,
            SubtitleTrackId = -1
        });
    }

    public void Play()
    {
        PlayCalls++;
        Update(Snapshot with { IsPlaying = true });
    }

    public void Pause()
    {
        PauseCalls++;
        Update(Snapshot with { IsPlaying = false });
    }

    public void Stop()
    {
        StopCalls++;
        Update(Snapshot with { IsPlaying = false, PositionMs = 0 });
    }

    public void Seek(long milliseconds)
    {
        SeekPositions.Add(milliseconds);
        Update(Snapshot with { PositionMs = milliseconds });
    }

    public void SetVolume(int volume) => Update(Snapshot with { Volume = volume });
    public void SetMuted(bool muted) => Update(Snapshot with { IsMuted = muted });
    public void SetRate(float rate) => Update(Snapshot with { Rate = rate });
    public void SetAudioTrack(int id) => Update(Snapshot with { AudioTrackId = id });
    public void SetSubtitleTrack(int id) => Update(Snapshot with { SubtitleTrackId = id });
    public void SetAudioDelay(long milliseconds) => Update(Snapshot with { AudioDelayMs = milliseconds });
    public void SetSubtitleDelay(long milliseconds) => Update(Snapshot with { SubtitleDelayMs = milliseconds });
    public void AddSubtitle(string path) => SubtitlePaths.Add(path);
    public void Dispose() => DisposeCalls++;

    public void Update(PlayerSnapshot snapshot)
    {
        Snapshot = snapshot;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RaiseError(string message) => Error?.Invoke(this, message);
}
