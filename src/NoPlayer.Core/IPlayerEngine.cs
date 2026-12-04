namespace NoPlayer.Core;

/// <summary>Controls local media playback. Events may arrive on a background thread.</summary>
public interface IPlayerEngine : IDisposable
{
    object NativePlayer { get; }
    PlayerSnapshot Snapshot { get; }
    event EventHandler? StateChanged;
    event EventHandler<string>? Error;

    /// <summary>Loads an existing local file and starts playback.</summary>
    void Open(string path);
    void Play();
    void Pause();
    void Stop();
    void Seek(long milliseconds);
    void SetVolume(int volume);
    void SetMuted(bool muted);
    void SetRate(float rate);
    void SetAudioTrack(int id);
    void SetSubtitleTrack(int id);
    void SetAudioDelay(long milliseconds);
    void SetSubtitleDelay(long milliseconds);
    void AddSubtitle(string path);
}
