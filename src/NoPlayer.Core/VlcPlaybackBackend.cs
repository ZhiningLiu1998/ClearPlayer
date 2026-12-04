using LibVLCSharp.Shared;
using LibVLCSharp.Shared.Structures;

namespace NoPlayer.Core;

internal sealed class VlcPlaybackBackend : IPlaybackBackend
{
    private readonly LibVLC _libVlc;
    private readonly MediaPlayer _player;
    private int _hasPlayableStream;
    private int _errorReported;
    private int _chapterTitle = int.MinValue;
    private int _chapterCount = int.MinValue;
    private IReadOnlyList<MediaChapter> _chapters = [];

    internal VlcPlaybackBackend(params string[] options)
    {
        LibVLCSharp.Shared.Core.Initialize();
        _libVlc = new LibVLC(["--no-video-title-show", .. options]);
        try
        {
            _player = new MediaPlayer(_libVlc)
            {
                EnableHardwareDecoding = true,
                EnableKeyInput = false,
                EnableMouseInput = false
            };
        }
        catch
        {
            _libVlc.Dispose();
            throw;
        }
        Subscribe();
    }

    public object NativePlayer => _player;
    public bool IsSeekable => _player.IsSeekable;
    public bool HasEnded => _player.State == VLCState.Ended;
    public event EventHandler? StateChanged;
    public event EventHandler? PlaybackError;

    public PlayerSnapshot ReadSnapshot()
    {
        var chapters = ReadChapters();
        return new()
        {
            IsPlaying = _player.IsPlaying,
            PositionMs = HasEnded ? _player.Length : _player.Time,
            DurationMs = _player.Length,
            Volume = _player.Volume,
            IsMuted = _player.Mute,
            Rate = _player.Rate,
            AudioTracks = Tracks(_player.AudioTrackDescription, "Audio"),
            SubtitleTracks = Tracks(_player.SpuDescription, "Subtitle"),
            AudioTrackId = _player.AudioTrack,
            SubtitleTrackId = _player.Spu,
            Chapters = chapters,
            ChapterIndex = chapters.Count == 0 ? -1 : _player.Chapter
        };
    }

    public void Open(string path)
    {
        Volatile.Write(ref _hasPlayableStream, 0);
        Volatile.Write(ref _errorReported, 0);
        _chapterTitle = _chapterCount = int.MinValue;
        _chapters = [];
        using var media = new Media(_libVlc, path, FromType.FromPath);
        _player.Media = media;
    }

    public bool Play()
    {
        Volatile.Write(ref _errorReported, 0);
        return _player.Play();
    }
    public void Pause() => _player.SetPause(true);
    public void Stop() => _player.Stop();
    public void Seek(long milliseconds) => _player.Time = milliseconds;
    public void SetVolume(int volume) => _player.Volume = volume;
    public void SetMuted(bool muted) => _player.Mute = muted;
    public bool SetRate(float rate) => _player.SetRate(rate) == 0;
    public bool SetAudioTrack(int id) => _player.SetAudioTrack(id);
    public bool SetAudioDelay(long milliseconds) => _player.SetAudioDelay(milliseconds * 1000);
    public bool SetSubtitleDelay(long milliseconds) => _player.SetSpuDelay(milliseconds * 1000);
    public bool SetSubtitleTrack(int id)
    {
        var previousId = _player.Spu;
        if (!_player.SetSpu(id))
            return false;
        // Re-selecting a track does not re-read a cue discarded when subtitles were turned off.
        if (id >= 0 && id != previousId && _player.IsSeekable)
        {
            var position = _player.Time;
            if (position >= 0)
                _player.Time = position;
        }
        return true;
    }
    public bool AddSubtitle(string path) => _player.AddSlave(MediaSlaveType.Subtitle, new Uri(path).AbsoluteUri, true);

    public void Dispose()
    {
        Unsubscribe();
        _player.Stop();
        _player.Dispose();
        _libVlc.Dispose();
    }

    private static IReadOnlyList<MediaTrack> Tracks(TrackDescription[] tracks, string kind) =>
        Array.AsReadOnly(tracks.Select(track => new MediaTrack(track.Id,
            track.Id == -1 ? "Off" : string.IsNullOrWhiteSpace(track.Name) ? $"{kind} {track.Id}" : track.Name))
            .ToArray());

    private IReadOnlyList<MediaChapter> ReadChapters()
    {
        var title = _player.Title;
        var count = _player.ChapterCount;
        if (title == _chapterTitle && count == _chapterCount && (count <= 0 || _chapters.Count == count))
            return _chapters;
        _chapterTitle = title;
        _chapterCount = count;
        _chapters = count <= 0 ? [] : Array.AsReadOnly(_player.FullChapterDescriptions()
            .Select((chapter, index) => new MediaChapter(index,
                string.IsNullOrWhiteSpace(chapter.Name) ? $"Chapter {index + 1}" : chapter.Name.Trim(),
                Math.Max(0, chapter.TimeOffset), Math.Max(0, chapter.Duration)))
            .ToArray());
        return _chapters;
    }

    private void Changed(object? sender, EventArgs args) => StateChanged?.Invoke(this, EventArgs.Empty);

    private void Failed(object? sender, EventArgs args)
    {
        if (Interlocked.Exchange(ref _errorReported, 1) == 0)
            PlaybackError?.Invoke(this, EventArgs.Empty);
    }

    private void TrackAdded(object? sender, MediaPlayerESAddedEventArgs args)
    {
        if (args.Type is TrackType.Audio or TrackType.Video)
            Volatile.Write(ref _hasPlayableStream, 1);
        Changed(sender, args);
    }

    private void Ended(object? sender, EventArgs args)
    {
        // Some demuxers report a normal end even when a file contains no audio or video.
        if (Volatile.Read(ref _hasPlayableStream) == 0)
            Failed(sender, args);
        else
            Changed(sender, args);
    }

    private void Subscribe()
    {
        _player.Opening += Changed;
        _player.Playing += Changed;
        _player.Paused += Changed;
        _player.Stopped += Changed;
        _player.EndReached += Ended;
        _player.TimeChanged += Changed;
        _player.LengthChanged += Changed;
        _player.SeekableChanged += Changed;
        _player.ESAdded += TrackAdded;
        _player.ESDeleted += Changed;
        _player.ESSelected += Changed;
        _player.ChapterChanged += Changed;
        _player.TitleChanged += Changed;
        _player.VolumeChanged += Changed;
        _player.Muted += Changed;
        _player.Unmuted += Changed;
        _player.EncounteredError += Failed;
    }

    private void Unsubscribe()
    {
        _player.Opening -= Changed;
        _player.Playing -= Changed;
        _player.Paused -= Changed;
        _player.Stopped -= Changed;
        _player.EndReached -= Ended;
        _player.TimeChanged -= Changed;
        _player.LengthChanged -= Changed;
        _player.SeekableChanged -= Changed;
        _player.ESAdded -= TrackAdded;
        _player.ESDeleted -= Changed;
        _player.ESSelected -= Changed;
        _player.ChapterChanged -= Changed;
        _player.TitleChanged -= Changed;
        _player.VolumeChanged -= Changed;
        _player.Muted -= Changed;
        _player.Unmuted -= Changed;
        _player.EncounteredError -= Failed;
    }
}
