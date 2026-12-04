namespace NoPlayer.Core;

/// <summary>The native boundary; callbacks must not wait for their subscribers.</summary>
internal interface IPlaybackBackend : IDisposable
{
    object NativePlayer { get; }
    bool IsSeekable { get; }
    bool HasEnded { get; }
    PlayerSnapshot ReadSnapshot();
    event EventHandler? StateChanged;
    event EventHandler? PlaybackError;
    void Open(string path);
    bool Play();
    void Pause();
    void Stop();
    void Seek(long milliseconds);
    void SetVolume(int volume);
    void SetMuted(bool muted);
    bool SetRate(float rate);
    bool SetAudioTrack(int id);
    bool SetSubtitleTrack(int id);
    bool SetAudioDelay(long milliseconds);
    bool SetSubtitleDelay(long milliseconds);
    bool AddSubtitle(string path);
}
