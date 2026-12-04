using Avalonia.Threading;
using No.Appearance;
using NoPlayer.Core;

namespace NoPlayer.App;

// Volume, mute, repeat and shuffle, kept in the settings file the other choices share. Loading never writes. A change
// is written a second after the last one and when the window closes, and only the keys whose value differs from the
// file's are written.
public partial class MainWindow
{
    private const string VolumeKey = "volume";
    private const string MutedKey = "muted";
    private const string RepeatKey = "repeat";
    private const string ShuffleKey = "shuffle";

    private readonly DispatcherTimer _playbackSaveTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private AppSettingsFile? _playbackSettings;
    private PlaybackChoices _savedPlayback = PlaybackChoices.Default;
    private bool _playbackSaveFailed;

    // A missing or unusable value keeps the default, which is what the file is taken to hold.
    private void InitializePlaybackSettings(AppSettingsFile? settings)
    {
        _playbackSaveTimer.Tick += (_, _) => SavePlaybackSettings();
        _playbackSettings = settings;
        if (settings is null)
            return;
        var saved = PlaybackChoices.Default;
        if (settings.ReadInteger(VolumeKey) is int volume and >= 0 and <= 100 &&
            Try(() => _engine.SetVolume(volume), report: false))
            saved = saved with { Volume = volume };
        if (settings.ReadBoolean(MutedKey) is bool muted && Try(() => _engine.SetMuted(muted), report: false))
            saved = saved with { Muted = muted };
        if (ParseRepeat(settings.ReadString(RepeatKey)) is { } repeat)
        {
            _playlist.Repeat = repeat;
            saved = saved with { Repeat = repeat };
        }
        if (settings.ReadBoolean(ShuffleKey) is bool shuffle)
        {
            _playlist.Shuffle = shuffle;
            saved = saved with { Shuffle = shuffle };
        }
        _savedPlayback = saved;
    }

    // After each change the user makes; a slider drag writes once, after it ends.
    private void QueuePlaybackSave()
    {
        if (_playbackSettings is null || _closed)
            return;
        _playbackSaveTimer.Stop();
        _playbackSaveTimer.Start();
    }

    private void FlushPlaybackSettings()
    {
        if (_playbackSaveTimer.IsEnabled)
            SavePlaybackSettings();
    }

    private void SavePlaybackSettings()
    {
        _playbackSaveTimer.Stop();
        if (_playbackSettings is not { } file)
            return;
        var snapshot = _engine.Snapshot;
        var current = new PlaybackChoices(snapshot.Volume, snapshot.IsMuted, _playlist.Repeat, _playlist.Shuffle);
        var saved = _savedPlayback;
        var failed = false;
        if (current.Volume != saved.Volume)
            Keep(file.Write(VolumeKey, current.Volume), saved with { Volume = current.Volume });
        if (current.Muted != saved.Muted)
            Keep(file.Write(MutedKey, current.Muted), saved with { Muted = current.Muted });
        if (current.Repeat != saved.Repeat)
            Keep(file.Write(RepeatKey, RepeatValue(current.Repeat)), saved with { Repeat = current.Repeat });
        if (current.Shuffle != saved.Shuffle)
            Keep(file.Write(ShuffleKey, current.Shuffle), saved with { Shuffle = current.Shuffle });
        _savedPlayback = saved;
        // One banner for a failure; later ones stay quiet until a write succeeds. Playback goes on either way.
        if (failed && !_playbackSaveFailed && !_closed)
            ShowMessage("Couldn't save playback settings.", MessageKind.Error);
        _playbackSaveFailed = failed;

        void Keep(bool written, PlaybackChoices next)
        {
            if (written)
                saved = next;
            else
                failed = true;
        }
    }

    private static PlaylistRepeat? ParseRepeat(string? value) => value switch
    {
        "off" => PlaylistRepeat.Off,
        "all" => PlaylistRepeat.All,
        "one" => PlaylistRepeat.One,
        _ => null
    };

    private static string RepeatValue(PlaylistRepeat repeat) => repeat switch
    {
        PlaylistRepeat.All => "all",
        PlaylistRepeat.One => "one",
        _ => "off"
    };

    private readonly record struct PlaybackChoices(int Volume, bool Muted, PlaylistRepeat Repeat, bool Shuffle)
    {
        public static PlaybackChoices Default => new(100, false, PlaylistRepeat.Off, false);
    }
}
