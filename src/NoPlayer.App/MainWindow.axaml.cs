using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using No.Appearance;
using No.AppUpdates;
using NoPlayer.App.Controls;
using NoPlayer.Core;
using VlcMediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace NoPlayer.App;

/// <summary>A playlist row. Rows are kept while their file stays in the list so keyboard focus survives updates.</summary>
public sealed class PlaylistEntry(string path) : INotifyPropertyChanged
{
    private bool _isCurrent;

    public string Path { get; } = path;
    public string Name { get; } = System.IO.Path.GetFileName(path);

    public bool IsCurrent
    {
        get => _isCurrent;
        set
        {
            if (_isCurrent == value)
                return;
            _isCurrent = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCurrent)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class MainWindow : Window
{
    private const long ShortSeekMs = 5_000;
    private const long LongSeekMs = 30_000;
    private const int VolumeStep = 5;
    private const double NarrowWidth = 600;

    private static readonly float[] Rates = [0.25f, 0.5f, 0.75f, 1f, 1.25f, 1.5f, 1.75f, 2f, 3f, 4f];

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static readonly FilePickerFileType[] MediaFileTypes =
        [new("Media files") { Patterns = MediaFiles.MediaPatterns }, FilePickerFileTypes.All];

    private static readonly FilePickerFileType[] SubtitleFileTypes =
        [new("Subtitles") { Patterns = MediaFiles.SubtitlePatterns }, FilePickerFileTypes.All];

    private readonly IPlayerEngine _engine;
    private readonly PlaybackHistory _history;
    private readonly IAppIconSettings? _iconSettings;
    private readonly Playlist _playlist = new();
    private readonly ObservableCollection<PlaylistEntry> _entries = [];
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer _messageTimer = new();
    private readonly DispatcherTimer _hideControlsTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private readonly DispatcherTimer _pointerTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly bool _initialized;

    private PlayerSnapshot _shown = new();
    private string? _loadedPath;
    private Control? _frameTitleContent;
    private TextBlock? _frameTitle;
    private Action? _messageAction;
    private int _updateQueued;
    private bool _syncing;
    private bool _seeking;
    private bool _closed;
    private bool _compact;
    private bool _playlistOpen;
    private bool _playlistBeforeFullscreen;
    private bool _pointerOverTransport;
    private bool _controlsCollapsed;
    private bool _dialogOpen;
    private bool _spaceDown;
    private bool _playbackFailed;
    private WindowState _stateBeforeFullscreen = WindowState.Normal;
    private CompactRestore? _beforeCompact;
    private string? _tracksMenuKey;
    private PixelPoint? _lastPointer;

    public MainWindow() : this(AppIcons.SettingsFile()) { }

    // All choices share one settings file, so saving one keeps the others. The update service is created here, after the
    // window, so that tests never start one.
    private MainWindow(AppSettingsFile settings)
        : this(new VlcPlayerEngine(), null, new BackdropSettingsFile(settings), null, new AppIconSettingsFile(settings),
            playbackSettings: settings)
    {
        InitializeUpdates(AppUpdateService.CreateDefault("NoPlayer"));
    }

    /// <summary>The frosted window backdrop and its switch state.</summary>
    public WindowBackdrop Backdrop { get; }

    /// <summary>The icon the window, the taskbar and the brand row show.</summary>
    public AppIconStyle IconStyle { get; private set; }

    /// <param name="backdropSettings">Where the frosted-glass choice is kept; null keeps it in memory only.</param>
    /// <param name="backdropPolicy">System settings that allow the frost; null reads the operating system.</param>
    /// <param name="iconSettings">Where the icon choice is kept; null keeps it in memory only.</param>
    /// <param name="updates">The update service; null hides Updates.</param>
    /// <param name="playbackSettings">Where volume, mute, repeat and shuffle are kept; null keeps them in memory only.</param>
    public MainWindow(IPlayerEngine engine, PlaybackHistory? history = null,
        IBackdropSettings? backdropSettings = null, IBackdropPolicy? backdropPolicy = null,
        IAppIconSettings? iconSettings = null, IAppUpdateService? updates = null,
        AppSettingsFile? playbackSettings = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _history = history ?? new PlaybackHistory();
        _iconSettings = iconSettings;
        InitializeComponent();
        DarkTitleBar.Apply(this);
        WindowCorners.Attach(this);
        IconStyle = iconSettings?.Load() ?? AppIconStyle.Simple;
        ShowIconStyle();
        BindIconChoices();
        // Runs after WindowCorners' own handler, so the icon it shows in an app-drawn title bar stays hidden.
        TemplateApplied += (_, e) =>
        {
            _frameTitleContent = e.NameScope.Find<Control>("PART_TitleContent");
            _frameTitle = e.NameScope.Find<TextBlock>("PART_Title");
            if (e.NameScope.Find<Image>("PART_Icon") is { } icon)
                icon.IsVisible = false;
            ShowFrameTitle();
        };
        Backdrop = WindowBackdrop.Attach(this, "SurfaceBaseBrush", backdropSettings, backdropPolicy);
        Backdrop.BindControls(GlassFrostedChoice, GlassLiquidChoice, GlassStrengthSlider, GlassStrengthReading,
            FrostedGlassReason, GlassSaveError);
        // Liquid glass: the control bar and the playlist are the panes; the brand row stays on the solid ground.
        LiquidField.Panes = [TransportBar, PlaylistPanel];
        // Updates opens its own window: Settings closes first, then the row's other handlers run.
        UpdatesButton.Click += (_, _) => SettingsButton.Flyout?.Hide();

        if (engine.NativePlayer is VlcMediaPlayer player)
            VideoView.MediaPlayer = player;
        engine.StateChanged += OnEngineStateChanged;
        engine.Error += OnEngineError;

        BuildSpeedMenu();

        SeekSlider.AddHandler(PointerPressedEvent, (_, _) => _seeking = true, RoutingStrategies.Tunnel, true);
        SeekSlider.AddHandler(PointerReleasedEvent, (_, _) => CommitSeek(), RoutingStrategies.Bubble, true);
        SeekSlider.AddHandler(Thumb.DragCompletedEvent, (_, _) => CommitSeek(), RoutingStrategies.Bubble, true);
        SeekSlider.PointerCaptureLost += (_, _) => CommitSeek();
        SeekSlider.ValueChanged += OnSeekValueChanged;
        VolumeSlider.ValueChanged += OnVolumeValueChanged;
        MuteButton.AddHandler(PointerWheelChangedEvent, OnVolumeWheel, RoutingStrategies.Bubble, true);
        VolumeSlider.AddHandler(PointerWheelChangedEvent, OnVolumeWheel, RoutingStrategies.Bubble, true);

        TransportBar.PointerEntered += (_, _) =>
        {
            _pointerOverTransport = true;
            _hideControlsTimer.Stop();
            SetControlsCollapsed(false);
        };
        TransportBar.PointerExited += (_, _) =>
        {
            _pointerOverTransport = false;
            RestartHideTimer();
        };

        _saveTimer.Tick += (_, _) => SaveResumePosition();
        _messageTimer.Tick += (_, _) => HideMessage();
        _hideControlsTimer.Tick += (_, _) =>
        {
            _hideControlsTimer.Stop();
            if (CanCollapseControls())
                SetControlsCollapsed(true);
        };

        _pointerTimer.Tick += (_, _) => PollPointer();
        AddHandler(PointerMovedEvent, (_, _) => OnPointerActivity(), RoutingStrategies.Tunnel, true);
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        PlaylistList.AddHandler(KeyDownEvent, OnPlaylistNavigated, RoutingStrategies.Bubble, true);
        AddHandler(KeyUpEvent, OnPreviewKeyUp, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => _spaceDown = false;
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => PlaylistPanel.Classes.Set("drop", false));

        InitializePlayback(playbackSettings);
        InitializeUpdates(updates);

        PlaylistList.ItemsSource = _entries;
        _initialized = true;
        RefreshPlaylist();
        UpdateWidthClasses();
        ApplySnapshot(engine.Snapshot);
    }

    // MainWindow.Updates.cs implements it. The injectable constructor calls it with its argument, and the production
    // constructor once more with the real service.
    partial void InitializeUpdates(IAppUpdateService? updates);

    /// <summary>Replaces the playlist with the given files and folders and plays the first file.</summary>
    public void OpenFiles(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var selection = MediaFiles.Resolve(paths);
        if (selection.Media.Count == 0)
        {
            if (selection.Subtitles.Count > 0 && _loadedPath is not null)
                AddSubtitles(selection.Subtitles);
            else if (selection.Subtitles.Count > 0)
                ShowMessage("Open a video before adding subtitles.", MessageKind.Error);
            else
                ShowSkipped(selection.Skipped);
            return;
        }

        if (!Try(() => _playlist.Replace(selection.Media)))
            return;
        OpenCurrent();
        if (_loadedPath is null)
            return;
        if (selection.Subtitles.Count > 0)
            AddSubtitles(selection.Subtitles);
        else if (selection.Skipped.Count > 0)
            ShowSkipped(selection.Skipped);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (!_initialized)
            return;
        if (change.Property == WindowStateProperty)
            OnWindowStateChanged(change.GetOldValue<WindowState>(), change.GetNewValue<WindowState>());
        else if (change.Property == ClientSizeProperty)
            UpdateWidthClasses();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel)
            Shutdown();
    }

    protected override void OnClosed(EventArgs e)
    {
        // Also covers a native window that was destroyed without a close request.
        Shutdown();
        base.OnClosed(e);
    }

    private void Shutdown()
    {
        if (_closed)
            return;
        _closed = true;
        SaveResumePosition();
        FlushPlaybackSettings();
        _saveTimer.Stop();
        _messageTimer.Stop();
        _hideControlsTimer.Stop();
        _pointerTimer.Stop();
        _engine.StateChanged -= OnEngineStateChanged;
        _engine.Error -= OnEngineError;
        // Detach while the native player is still alive.
        VideoView.MediaPlayer = null;
        _engine.Dispose();
    }

    private void OpenCurrent()
    {
        var path = _playlist.CurrentPath;
        if (path is null)
            return;
        SaveResumePosition();
        HideMessage();
        _playbackFailed = false;
        _loadedPath = path;
        if (Try(() => _engine.Open(path)))
        {
            var resume = ResumePosition(path);
            if (resume > 0 && Try(() => _engine.Seek(resume)))
                ShowMessage($"Resumed at {FormatTime(resume, resume >= 3_600_000)}", MessageKind.Info,
                    "Start over", () => Seek(0));
        }
        else
        {
            _loadedPath = null;
            Try(_engine.Stop, report: false);
        }
        RefreshPlaylist();
        ApplySnapshot(_engine.Snapshot);
    }

    private void TogglePlayPause()
    {
        if (_loadedPath is null)
        {
            OpenCurrent();
            return;
        }
        if (_engine.Snapshot.IsPlaying)
        {
            Try(_engine.Pause);
            SaveResumePosition();
        }
        else
        {
            Try(_engine.Play);
        }
    }

    private void PlayNext()
    {
        if (_playlist.Next() is not null)
            OpenCurrent();
    }

    private void PlayPrevious()
    {
        if (_playlist.Previous() is not null)
            OpenCurrent();
    }

    private void Seek(long position)
    {
        if (_loadedPath is null)
            return;
        var duration = _engine.Snapshot.DurationMs;
        position = Math.Max(0, duration > 0 ? Math.Min(position, duration) : position);
        Try(() => _engine.Seek(position));
    }

    private void SeekBy(long delta)
    {
        if (_loadedPath is not null)
            Seek(_engine.Snapshot.PositionMs + delta);
    }

    private void CommitSeek()
    {
        if (!_seeking)
            return;
        _seeking = false;
        Seek((long)SeekSlider.Value);
    }

    private void ChangeVolume(int delta) => SetVolume(Math.Clamp(_engine.Snapshot.Volume + delta, 0, 100));

    private void SetVolume(int volume)
    {
        if (Try(() => _engine.SetVolume(volume)) && volume > 0 && _engine.Snapshot.IsMuted)
            Try(() => _engine.SetMuted(false));
        QueuePlaybackSave();
    }

    private void ToggleMute()
    {
        Try(() => _engine.SetMuted(!_engine.Snapshot.IsMuted));
        QueuePlaybackSave();
    }

    private void SetRate(float rate) => Try(() => _engine.SetRate(rate));

    private void StepRate(int direction)
    {
        var current = _engine.Snapshot.Rate;
        var index = direction > 0
            ? Array.FindIndex(Rates, rate => rate > current + 0.01f)
            : Array.FindLastIndex(Rates, rate => rate < current - 0.01f);
        if (index >= 0)
            SetRate(Rates[index]);
    }

    private void SetAudioTrack(int id) => Try(() => _engine.SetAudioTrack(id));

    private void SetSubtitleTrack(int id) => Try(() => _engine.SetSubtitleTrack(id));

    private void CycleAudioTrack()
    {
        if (_loadedPath is null)
            return;
        var snapshot = _engine.Snapshot;
        var tracks = snapshot.AudioTracks.Where(track => track.Id >= 0).ToList();
        if (tracks.Count < 2)
        {
            ShowMessage(tracks.Count == 0 ? "No audio tracks" : "Only one audio track", MessageKind.Info);
            return;
        }
        var next = tracks[(tracks.FindIndex(track => track.Id == snapshot.AudioTrackId) + 1) % tracks.Count];
        if (Try(() => _engine.SetAudioTrack(next.Id)))
            ShowMessage("Audio: " + next.Name, MessageKind.Info);
    }

    private void CycleSubtitleTrack()
    {
        if (_loadedPath is null)
            return;
        var snapshot = _engine.Snapshot;
        var tracks = snapshot.SubtitleTracks.Where(track => track.Id >= 0).Prepend(new MediaTrack(-1, "Off")).ToList();
        if (tracks.Count < 2)
        {
            ShowMessage("No subtitles", MessageKind.Info);
            return;
        }
        var next = tracks[(tracks.FindIndex(track => track.Id == snapshot.SubtitleTrackId) + 1) % tracks.Count];
        if (Try(() => _engine.SetSubtitleTrack(next.Id)))
            ShowMessage("Subtitles: " + next.Name, MessageKind.Info);
    }

    private void AddSubtitles(IReadOnlyList<string> paths)
    {
        foreach (var path in paths)
        {
            if (!Try(() => _engine.AddSubtitle(path)))
                return;
        }
        ShowMessage(paths.Count == 1
                ? $"Added subtitles \"{Path.GetFileName(paths[0])}\""
                : $"Added {paths.Count} subtitle files",
            MessageKind.Info);
    }

    private void AddFiles(IEnumerable<string> paths)
    {
        var selection = MediaFiles.Resolve(paths);
        var before = _playlist.Count;
        if (selection.Media.Count > 0 && !Try(() => _playlist.Add(selection.Media)))
            return;
        RefreshPlaylist();
        if (_loadedPath is null && _playlist.Count > before)
        {
            _playlist.Select(before);
            OpenCurrent();
        }
        if (selection.Subtitles.Count > 0 && _loadedPath is not null)
            AddSubtitles(selection.Subtitles);
        else if (selection.Skipped.Count > 0)
            ShowSkipped(selection.Skipped);
    }

    private void PlaySelected()
    {
        var index = PlaylistList.SelectedIndex;
        if (index < 0 || index >= _playlist.Count)
            return;
        _playlist.Select(index);
        OpenCurrent();
    }

    private void RemoveSelected()
    {
        var index = PlaylistList.SelectedIndex;
        if (index < 0 || index >= _playlist.Count)
            return;
        if (index == _playlist.CurrentIndex)
            Unload();
        _playlist.RemoveAt(index);
        RefreshPlaylist(Math.Min(index, _playlist.Count - 1));
        ApplySnapshot(_engine.Snapshot);
    }

    private void ClearPlaylist()
    {
        if (_playlist.Count == 0)
            return;
        var items = _playlist.Items.ToArray();
        var current = _playlist.CurrentIndex;
        Unload();
        _playlist.Clear();
        RefreshPlaylist();
        ApplySnapshot(_engine.Snapshot);
        ShowMessage("Playlist cleared", MessageKind.Info, "Undo", () => RestorePlaylist(items, current));
    }

    private void RestorePlaylist(IReadOnlyList<string> items, int current)
    {
        var existing = items.Where(File.Exists).ToList();
        if (existing.Count == 0 || !Try(() => _playlist.Replace(existing)))
            return;
        var index = current >= 0 && current < items.Count ? existing.IndexOf(items[current]) : -1;
        if (index > 0)
            _playlist.Select(index);
        RefreshPlaylist();
        ApplySnapshot(_engine.Snapshot);
    }

    private void Unload()
    {
        if (_loadedPath is null)
            return;
        SaveResumePosition();
        Try(_engine.Stop, report: false);
        _loadedPath = null;
        HideMessage();
    }

    private void SaveResumePosition()
    {
        if (_loadedPath is null)
            return;
        var snapshot = _engine.Snapshot;
        if (!SamePath(snapshot.Path, _loadedPath))
            return;
        try
        {
            _history.Save(_loadedPath, Math.Max(0, snapshot.PositionMs), Math.Max(0, snapshot.DurationMs));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Resume positions are a convenience; playback continues without them.
        }
    }

    private long ResumePosition(string path)
    {
        try
        {
            return _history.GetResumePosition(path);
        }
        catch (ArgumentException)
        {
            return 0;
        }
    }

    private void OnEngineStateChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _updateQueued, 1) != 0)
            return;
        Dispatcher.UIThread.Post(() =>
        {
            Volatile.Write(ref _updateQueued, 0);
            if (!_closed)
                ApplySnapshot(_engine.Snapshot);
        });
    }

    private void OnEngineError(object? sender, string message) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (_closed)
                return;
            ShowMessage(message, MessageKind.Error);
            // A file that never started (no duration, not playing) is not marked as playing.
            var snapshot = _engine.Snapshot;
            if (_loadedPath is not null && !snapshot.IsPlaying && snapshot.DurationMs == 0)
            {
                _playbackFailed = true;
                RefreshPlaylist();
            }
        });

    private void ApplySnapshot(PlayerSnapshot snapshot)
    {
        var previous = _shown;
        _shown = snapshot;
        var loaded = _loadedPath is not null && SamePath(snapshot.Path, _loadedPath);
        var playing = loaded && snapshot.IsPlaying;
        var duration = loaded ? Math.Max(0, snapshot.DurationMs) : 0;
        var position = loaded ? Math.Max(0, snapshot.PositionMs) : 0;
        if (duration > 0)
            position = Math.Min(position, duration);
        var hours = duration >= 3_600_000 || position >= 3_600_000;
        TimeText.Width = DurationText.Width = hours ? 52 : 40;

        PlayPauseIcon.FillData = IconGeometry(playing ? "IconPause" : "IconPlay");
        AutomationProperties.SetName(PlayPauseButton, playing ? "Pause" : "Play");
        ToolTip.SetTip(PlayPauseButton, playing ? "Pause (Space)" : "Play (Space)");

        _syncing = true;
        SeekSlider.Maximum = Math.Max(1, duration);
        if (!_seeking)
        {
            SeekSlider.Value = position;
            TimeText.Text = loaded ? FormatTime(position, hours) : string.Empty;
        }
        VolumeSlider.Value = snapshot.Volume;
        _syncing = false;
        SeekSlider.IsEnabled = loaded && duration > 0;
        DurationText.Text = !loaded ? string.Empty
            : duration > 0 ? "\u2212" + FormatTime(duration - position, hours) : FormatTime(0, hours);
        ProgressStrip.Maximum = Math.Max(1, duration);
        ProgressStrip.Value = position;

        var silent = snapshot.IsMuted || snapshot.Volume == 0;
        MuteIcon.Data = IconGeometry(silent ? "IconVolumeMuted" : snapshot.Volume < 50 ? "IconVolumeLow" : "IconVolumeHigh");
        AutomationProperties.SetName(MuteButton, snapshot.IsMuted ? "Unmute" : "Mute");
        ToolTip.SetTip(MuteButton, snapshot.IsMuted ? "Unmute (M)" : "Mute (M)");
        SpeedText.Text = FormatRate(snapshot.Rate);
        SpeedButton.Classes.Set("changed", Math.Abs(snapshot.Rate - 1f) > 0.01f);

        UpdateState();
        UpdateTracksMenu();
        ShowDelays(loaded ? snapshot : new PlayerSnapshot());

        if (playing)
            _saveTimer.Start();
        else
            _saveTimer.Stop();

        if (loaded && previous.IsPlaying && !snapshot.IsPlaying && SamePath(previous.Path, snapshot.Path))
        {
            SaveResumePosition();
            if (duration > 0 && snapshot.PositionMs >= duration)
                Dispatcher.UIThread.Post(OnMediaEnded);
        }

        if (_controlsCollapsed && !CanCollapseControls())
            SetControlsCollapsed(false);
        else if (!_controlsCollapsed && playing && WindowState == WindowState.FullScreen &&
                 !_hideControlsTimer.IsEnabled && !_pointerOverTransport)
            RestartHideTimer();
    }

    private void OnMediaEnded()
    {
        var snapshot = _engine.Snapshot;
        if (_closed || _loadedPath is null || snapshot.IsPlaying || !SamePath(snapshot.Path, _loadedPath))
            return;
        // Repeat one plays the same file again; Next and Previous still move.
        if (_playlist.NextAfterEnd() is not null)
            OpenCurrent();
    }

    private void UpdateState()
    {
        var hasItems = _playlist.Count > 0;
        EmptyState.IsVisible = !hasItems;
        VideoView.IsVisible = _loadedPath is not null;
        PlayPauseButton.IsEnabled = hasItems;
        PreviousButton.IsEnabled = _playlist.CanPrevious;
        NextButton.IsEnabled = _playlist.CanNext;
        MuteButton.IsEnabled = hasItems;
        VolumeSlider.IsEnabled = hasItems;
        SpeedButton.IsEnabled = hasItems;
        FullscreenButton.IsEnabled = hasItems || WindowState == WindowState.FullScreen;
        TracksButton.IsEnabled = _loadedPath is not null;
        ClearPlaylistButton.IsEnabled = hasItems;
        Title = _loadedPath is null ? "NoPlayer" : $"{Path.GetFileName(_loadedPath)} - NoPlayer";
        ShowFrameTitle();
    }

    // An app-drawn title bar shows the open file's name alone, as the system's shows the window title; the app name
    // is the brand row's, and with no file open the bar shows nothing. Window.Title is unchanged.
    private void ShowFrameTitle()
    {
        if (_frameTitleContent is null || _frameTitle is null)
            return;
        _frameTitle.Text = _loadedPath is null ? null : Path.GetFileName(_loadedPath);
        _frameTitleContent.IsVisible = _loadedPath is not null;
    }

    private void RefreshPlaylist(int? select = null)
    {
        var focused = PlaylistList.IsKeyboardFocusWithin;
        var selected = PlaylistList.SelectedIndex;
        SyncEntries();
        for (var i = 0; i < _entries.Count; i++)
            _entries[i].IsCurrent = _loadedPath is not null && !_playbackFailed && i == _playlist.CurrentIndex;

        // The selection is the user's; the playing item has its own marker.
        var index = select ?? (selected < _entries.Count ? selected : -1);
        PlaylistList.SelectedIndex = index;
        if (focused && !PlaylistList.IsKeyboardFocusWithin)
            (PlaylistList.ContainerFromIndex(index) ?? PlaylistList).Focus(NavigationMethod.Directional);

        PlaylistCount.Text = _playlist.Count == 0 ? string.Empty : _playlist.Count.ToString(CultureInfo.CurrentCulture);
        PlaylistEmptyText.IsVisible = _playlist.Count == 0;
        UpdateState();
    }

    // Updates rows in place; replacing them would discard the focused row.
    private void SyncEntries()
    {
        var items = _playlist.Items;
        for (var i = 0; i < items.Count; i++)
        {
            if (i < _entries.Count && _entries[i].Path == items[i])
                continue;
            var existing = -1;
            for (var j = i + 1; j < _entries.Count; j++)
            {
                if (_entries[j].Path == items[i])
                {
                    existing = j;
                    break;
                }
            }
            if (existing > i)
            {
                for (var j = existing - 1; j >= i; j--)
                    _entries.RemoveAt(j);
            }
            else
            {
                _entries.Insert(i, new PlaylistEntry(items[i]));
            }
        }
        while (_entries.Count > items.Count)
            _entries.RemoveAt(_entries.Count - 1);
    }

    private void BuildSpeedMenu()
    {
        var menu = (MenuFlyout)SpeedButton.Flyout!;
        foreach (var rate in Rates)
        {
            var item = new ChoiceMenuItem
            {
                Header = rate == 1f ? "1× (normal)" : FormatRate(rate),
                GroupName = "Speed",
                Tag = rate
            };
            item.Click += (_, _) => SetRate(rate);
            menu.Items.Add(item);
        }
        menu.Opening += (_, _) =>
        {
            var current = _engine.Snapshot.Rate;
            foreach (var item in menu.Items.OfType<MenuItem>())
                item.IsChecked = item.Tag is float rate && Math.Abs(rate - current) < 0.01f;
        };
        menu.Closed += (_, _) => RestartHideTimer();
    }

    // Items added while a MenuFlyout opens are not shown, so each track list gets a new flyout.
    private void UpdateTracksMenu()
    {
        var snapshot = _shown;
        var key = _loadedPath is null
            ? string.Empty
            : string.Join("\n", snapshot.AudioTracks.Concat(snapshot.SubtitleTracks).Select(track => $"{track.Id}:{track.Name}")) +
              $"\n{snapshot.AudioTrackId}/{snapshot.SubtitleTrackId}" + ChaptersKey(snapshot);
        if (key == _tracksMenuKey || TracksButton.Flyout?.IsOpen == true)
            return;
        _tracksMenuKey = key;
        TracksButton.Flyout = CreateTracksMenu(snapshot);
    }

    private MenuFlyout CreateTracksMenu(PlayerSnapshot snapshot)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.TopEdgeAlignedRight };
        var audio = snapshot.AudioTracks.Where(track => track.Id >= 0).ToList();
        if (audio.Count > 0)
        {
            menu.Items.Add(Section("Audio"));
            foreach (var track in audio)
                menu.Items.Add(Choice(track.Name, "Audio", track.Id == snapshot.AudioTrackId, () => SetAudioTrack(track.Id)));
            menu.Items.Add(new Separator());
        }
        menu.Items.Add(Section("Subtitles"));
        menu.Items.Add(Choice("Off", "Subtitles", snapshot.SubtitleTrackId < 0, () => SetSubtitleTrack(-1)));
        foreach (var track in snapshot.SubtitleTracks.Where(track => track.Id >= 0))
            menu.Items.Add(Choice(track.Name, "Subtitles", track.Id == snapshot.SubtitleTrackId, () => SetSubtitleTrack(track.Id)));
        menu.Items.Add(new Separator());
        var add = new MenuItem { Header = "Add subtitle file…" };
        add.Click += async (_, _) => await AddSubtitleWithPickerAsync();
        menu.Items.Add(add);
        // The steps open once the menu has closed, at the same button.
        var sync = new MenuItem { Header = "Adjust sync…" };
        sync.Click += (_, _) => Dispatcher.UIThread.Post(ShowSync);
        menu.Items.Add(sync);
        AddChapters(menu, snapshot);
        menu.Closed += (_, _) =>
        {
            RestartHideTimer();
            UpdateTracksMenu();
        };
        return menu;

        static MenuItem Section(string header) => new() { Header = header, IsEnabled = false, Classes = { "section" } };

        static MenuItem Choice(string header, string group, bool selected, Action select)
        {
            var item = new ChoiceMenuItem { Header = header, GroupName = group, IsChecked = selected };
            item.Click += (_, _) => select();
            return item;
        }
    }

    private async Task OpenWithPickerAsync()
    {
        var files = await PickFilesAsync("Open files", true, MediaFileTypes);
        if (files.Count > 0)
            OpenFiles(MediaFiles.SortNaturally(files));
    }

    private async Task AddWithPickerAsync()
    {
        var files = await PickFilesAsync("Add files", true, MediaFileTypes);
        if (files.Count > 0)
            AddFiles(MediaFiles.SortNaturally(files));
    }

    private async Task AddSubtitleWithPickerAsync()
    {
        if (_loadedPath is null)
            return;
        var files = await PickFilesAsync("Add subtitle file", false, SubtitleFileTypes);
        if (files.Count > 0 && _loadedPath is not null)
            AddSubtitles(files);
    }

    private async Task<IReadOnlyList<string>> PickFilesAsync(string title, bool multiple, IReadOnlyList<FilePickerFileType> types)
    {
        if (_dialogOpen || !StorageProvider.CanOpen)
            return [];
        _dialogOpen = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = multiple,
                FileTypeFilter = types
            });
            return files.Select(file => file.TryGetLocalPath()).OfType<string>().ToList();
        }
        catch (Exception error)
        {
            ShowMessage(error.Message, MessageKind.Error);
            return [];
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private async Task ShowShortcutsAsync()
    {
        if (_dialogOpen)
            return;
        _dialogOpen = true;
        try
        {
            await new ShortcutsWindow(Backdrop.Availability != BackdropAvailability.Unsupported) { Icon = Icon }.ShowDialog(this);
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    // In the order of AppIconStyles.All.
    private RadioButton[] IconChoiceButtons => [IconSimpleChoice, IconDotChoice, IconPixelChoice];

    // The brand row and, once Advanced has been expanded, the swatches show each style's frame for their size at the
    // window's scaling, not the largest frame scaled down.
    private void ShowIconImages()
    {
        BrandIcon.Source = AppIcons.Assets.GetBitmap(IconStyle, BrandIcon.Width, RenderScaling);
        if (IconSimpleChoice.Content is Image { Source: not null })
            ShowSwatchImages();
    }

    private void ShowSwatchImages()
    {
        for (var i = 0; i < AppIconStyles.All.Count; i++)
        {
            var image = (Image)IconChoiceButtons[i].Content!;
            image.Source = AppIcons.Assets.GetBitmap(AppIconStyles.All[i], image.Width, RenderScaling);
        }
    }

    // Settings opens with Advanced collapsed; its swatches load their images the first time it expands.
    private void BindIconChoices()
    {
        ((Flyout)SettingsButton.Flyout!).Opening += (_, _) => AdvancedButton.IsChecked = false;
        AdvancedButton.IsCheckedChanged += (_, _) =>
        {
            var expanded = AdvancedButton.IsChecked == true;
            AdvancedRows.IsVisible = expanded;
            if (!expanded || IconSimpleChoice.Content is Image { Source: not null })
                return;
            ShowSwatchImages();
        };
        // A screen with another scaling shows the icons again, from its own frames.
        ScalingChanged += (_, _) => ShowIconImages();
        for (var i = 0; i < AppIconStyles.All.Count; i++)
        {
            var choice = IconChoiceButtons[i];
            var style = AppIconStyles.All[i];
            choice.IsCheckedChanged += (_, _) =>
            {
                if (choice.IsChecked == true)
                    ChooseIconStyle(style);
            };
        }
        IconChoices.AddHandler(KeyDownEvent, OnIconChoiceKeyDown);
    }

    // A choice applies at once. When it cannot be saved, the previous icon stays and one line says so until a save
    // succeeds. The swatch goes back after the current change has finished, so the radio group is not re-entered.
    private void ChooseIconStyle(AppIconStyle style)
    {
        if (style == IconStyle)
            return;
        if (_iconSettings?.Save(style) == false)
        {
            IconSaveError.IsVisible = true;
            Dispatcher.UIThread.Post(ShowIconStyle);
            return;
        }
        IconSaveError.IsVisible = false;
        IconStyle = style;
        ShowIconStyle();
    }

    private void ShowIconStyle()
    {
        Icon = AppIcons.Assets.GetWindowIcon(IconStyle);
        ShowIconImages();
        var choices = IconChoiceButtons;
        for (var i = 0; i < choices.Length; i++)
        {
            var chosen = AppIconStyles.All[i] == IconStyle;
            choices[i].IsChecked = chosen;
            // Tab enters the swatches at the chosen one; arrow keys move between them.
            choices[i].IsTabStop = chosen;
        }
    }

    // Arrow keys move to the next or previous swatch and choose it, wrapping as a radio group does.
    private void OnIconChoiceKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None)
            return;
        var step = e.Key switch
        {
            Key.Left or Key.Up => -1,
            Key.Right or Key.Down => 1,
            _ => 0
        };
        var choices = IconChoiceButtons;
        var index = Array.IndexOf(choices, e.Source as RadioButton);
        if (step == 0 || index < 0)
            return;
        var next = choices[(index + step + choices.Length) % choices.Length];
        next.IsChecked = true;
        next.Focus(NavigationMethod.Directional);
        e.Handled = true;
    }

    private void SetFullscreen(bool fullscreen)
    {
        if (fullscreen == (WindowState == WindowState.FullScreen))
            return;
        if (fullscreen)
        {
            SetCompact(false);
            _stateBeforeFullscreen = WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
            WindowState = WindowState.FullScreen;
        }
        else
        {
            WindowState = _stateBeforeFullscreen;
        }
    }

    private void OnWindowStateChanged(WindowState oldState, WindowState newState)
    {
        var fullscreen = newState == WindowState.FullScreen;
        Root.Classes.Set("fullscreen", fullscreen);
        if (fullscreen && oldState != WindowState.FullScreen)
        {
            _playlistBeforeFullscreen = _playlistOpen;
            SetPlaylistOpen(false);
            RestartHideTimer();
            _lastPointer = PointerPosition.Read();
            if (_lastPointer is not null)
                _pointerTimer.Start();
        }
        else if (!fullscreen && oldState == WindowState.FullScreen)
        {
            _hideControlsTimer.Stop();
            _pointerTimer.Stop();
            SetControlsCollapsed(false);
            SetPlaylistOpen(_playlistBeforeFullscreen);
        }
        FullscreenButton.IsChecked = fullscreen;
        FullscreenIcon.Data = IconGeometry(fullscreen ? "IconExitFullscreen" : "IconFullscreen");
        ToolTip.SetTip(FullscreenButton, fullscreen ? "Exit full screen (F or Esc)" : "Full screen (F)");
        UpdateState();
    }

    private void SetCompact(bool compact)
    {
        CompactButton.IsChecked = compact;
        if (compact == _compact)
            return;
        if (compact)
        {
            SetFullscreen(false);
            _beforeCompact = new CompactRestore(Position, ClientSize, WindowState, _playlistOpen);
            SetPlaylistOpen(false);
            WindowState = WindowState.Normal;
            _compact = true;
            Root.Classes.Set("compact", true);
            MinWidth = 320;
            MinHeight = 200;
            Width = 480;
            Height = 340;
            Topmost = true;
        }
        else
        {
            _compact = false;
            Root.Classes.Set("compact", false);
            Topmost = false;
            MinWidth = 480;
            MinHeight = 320;
            if (_beforeCompact is { } restore)
            {
                Width = restore.Size.Width;
                Height = restore.Size.Height;
                Position = restore.Position;
                WindowState = restore.State;
                SetPlaylistOpen(restore.PlaylistOpen);
            }
            _beforeCompact = null;
        }
        ToolTip.SetTip(CompactButton, compact ? "Exit mini player (T)" : "Mini player, always on top (T)");
    }

    private void SetPlaylistOpen(bool open)
    {
        _playlistOpen = open;
        PlaylistPanel.IsVisible = open;
        PlaylistButton.IsChecked = open;
    }

    private void UpdateWidthClasses()
    {
        Root.Classes.Set("narrow", ClientSize.Width < NarrowWidth);
        PlaylistPanel.Width = Math.Round(Math.Clamp(ClientSize.Width * 0.28, 200, 300));
        Root.Classes.Set("slimPlaylist", PlaylistPanel.Width < SlimPlaylistWidth);
    }

    private bool CanCollapseControls() =>
        WindowState == WindowState.FullScreen && _shown.IsPlaying && _loadedPath is not null &&
        !_pointerOverTransport && SpeedButton.Flyout?.IsOpen != true && TracksButton.Flyout?.IsOpen != true &&
        !IsSyncOpen;

    private void RestartHideTimer()
    {
        _hideControlsTimer.Stop();
        if (WindowState == WindowState.FullScreen)
            _hideControlsTimer.Start();
    }

    private void OnPointerActivity()
    {
        if (WindowState == WindowState.FullScreen)
            RevealControls();
    }

    private void PollPointer()
    {
        var pointer = PointerPosition.Read();
        if (pointer is not { } position || pointer == _lastPointer)
            return;
        _lastPointer = pointer;
        if (new PixelRect(Position, PixelSize.FromSize(ClientSize, RenderScaling)).Contains(position))
            OnPointerActivity();
    }

    private void RevealControls()
    {
        SetControlsCollapsed(false);
        RestartHideTimer();
    }

    private void SetControlsCollapsed(bool collapsed)
    {
        if (_controlsCollapsed == collapsed)
            return;
        _controlsCollapsed = collapsed;
        TransportControls.IsVisible = !collapsed;
        ProgressStrip.IsVisible = collapsed;
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (WindowState == WindowState.FullScreen)
            RevealControls();
        // Keys typed in Settings belong to its rows: Space and Enter press them, arrow keys move between swatches.
        // Its flyout routes them through the window, as a pop-up does.
        if (e.Handled || IsInSettings(e.Source) || IsInSync(e.Source))
            return;

        var modifiers = e.KeyModifiers & ~KeyModifiers.Shift;
        var none = e.KeyModifiers == KeyModifiers.None;
        var shift = e.KeyModifiers == KeyModifiers.Shift;
        var ctrl = modifiers == KeyModifiers.Control;
        var inList = PlaylistList.IsKeyboardFocusWithin;
        var hasItems = _playlist.Count > 0;
        // Without media, full screen cannot be entered but can always be left.
        var fullscreen = WindowState == WindowState.FullScreen;
        switch (e.Key)
        {
            case Key.Space when none:
                // Holding the key repeats KeyDown; toggle once per press.
                if (!_spaceDown)
                    TogglePlayPause();
                _spaceDown = true;
                break;
            case Key.Left when none || ctrl:
                SeekBy(-(ctrl ? LongSeekMs : ShortSeekMs));
                break;
            case Key.Right when none || ctrl:
                SeekBy(ctrl ? LongSeekMs : ShortSeekMs);
                break;
            case Key.Up when none && !inList && hasItems:
                ChangeVolume(VolumeStep);
                break;
            case Key.Down when none && !inList && hasItems:
                ChangeVolume(-VolumeStep);
                break;
            case Key.M when none && hasItems:
                ToggleMute();
                break;
            case Key.F when none && (hasItems || fullscreen):
            case Key.F11 when none && (hasItems || fullscreen):
            case Key.Enter when e.KeyModifiers == KeyModifiers.Alt && (hasItems || fullscreen):
                SetFullscreen(WindowState != WindowState.FullScreen);
                break;
            case Key.Escape when WindowState == WindowState.FullScreen:
                SetFullscreen(false);
                break;
            case Key.N when none:
            case Key.PageDown when none && !inList:
                PlayNext();
                break;
            case Key.P when none:
            case Key.PageUp when none && !inList:
                PlayPrevious();
                break;
            case Key.OemOpenBrackets when none && hasItems:
                StepRate(-1);
                break;
            case Key.OemCloseBrackets when none && hasItems:
                StepRate(1);
                break;
            case Key.OemPlus when none && hasItems:
                SetRate(1f);
                break;
            case Key.B when none:
                CycleAudioTrack();
                break;
            case Key.V when none:
                CycleSubtitleTrack();
                break;
            case Key.L when none:
                SetPlaylistOpen(!_playlistOpen);
                break;
            case Key.R when none:
                CycleRepeat(announce: true);
                break;
            case Key.S when none:
                ToggleShuffle(announce: true);
                break;
            case Key.Z when none || shift:
                StepDelay(audio: shift, -DelayStepMs, announce: true);
                break;
            case Key.X when none || shift:
                StepDelay(audio: shift, DelayStepMs, announce: true);
                break;
            case Key.T when none:
                SetCompact(!_compact);
                break;
            case Key.G when none && Backdrop.Availability == BackdropAvailability.Available && !fullscreen:
                Backdrop.Preferred = !Backdrop.Preferred;
                break;
            case Key.O when ctrl:
                _ = OpenWithPickerAsync();
                break;
            case Key.F1 when none:
            case Key.OemQuestion when e.KeyModifiers == KeyModifiers.Shift:
                _ = ShowShortcutsAsync();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private bool IsInSettings(object? source) => source is Visual visual && SettingsPanel.IsVisualAncestorOf(visual);

    // Space acts on KeyDown. A focused button clicks on Space KeyUp, which would toggle a second time.
    private void OnPreviewKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || !_spaceDown)
            return;
        _spaceDown = false;
        e.Handled = true;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var files = e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects = files ? DragDropEffects.Copy : DragDropEffects.None;
        PlaylistPanel.Classes.Set("drop", files && IsOverPlaylist(e));
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        var onPlaylist = IsOverPlaylist(e);
        PlaylistPanel.Classes.Set("drop", false);
        var paths = e.DataTransfer.TryGetFiles()?.Select(item => item.TryGetLocalPath()).OfType<string>().ToList();
        if (paths is not { Count: > 0 })
            return;
        var sorted = MediaFiles.SortNaturally(paths);
        if (onPlaylist)
            AddFiles(sorted);
        else
            OpenFiles(sorted);
        Activate();
    }

    private bool IsOverPlaylist(DragEventArgs e) =>
        PlaylistPanel.IsVisible && e.Source is Visual target &&
        (target == PlaylistPanel || PlaylistPanel.IsVisualAncestorOf(target));

    private void OnSeekValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_syncing)
            return;
        if (_seeking)
        {
            var duration = (long)SeekSlider.Maximum;
            TimeText.Text = FormatTime((long)e.NewValue, duration >= 3_600_000);
            return;
        }
        Seek((long)e.NewValue);
    }

    private void OnVolumeValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_syncing)
            SetVolume((int)Math.Round(e.NewValue));
    }

    private void OnVolumeWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Delta.Y == 0)
            return;
        ChangeVolume(e.Delta.Y > 0 ? VolumeStep : -VolumeStep);
        e.Handled = true;
    }

    private void OnPlayPauseClick(object? sender, RoutedEventArgs e) => TogglePlayPause();
    private void OnPreviousClick(object? sender, RoutedEventArgs e) => PlayPrevious();
    private void OnNextClick(object? sender, RoutedEventArgs e) => PlayNext();
    private void OnMuteClick(object? sender, RoutedEventArgs e) => ToggleMute();
    private void OnPlaylistClick(object? sender, RoutedEventArgs e) => SetPlaylistOpen(!_playlistOpen);
    private void OnCompactClick(object? sender, RoutedEventArgs e) => SetCompact(!_compact);
    private void OnFullscreenClick(object? sender, RoutedEventArgs e) => SetFullscreen(WindowState != WindowState.FullScreen);
    // The brand row moves the window as its title bar does; a double click maximizes or restores it.
    private void OnBrandPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        if (e.ClickCount == 2)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else
            BeginMoveDrag(e);
        e.Handled = true;
    }
    private async void OnOpenClick(object? sender, RoutedEventArgs e) => await OpenWithPickerAsync();
    private async void OnAddFilesClick(object? sender, RoutedEventArgs e) => await AddWithPickerAsync();
    private async void OnShortcutsClick(object? sender, RoutedEventArgs e)
    {
        SettingsButton.Flyout?.Hide();
        await ShowShortcutsAsync();
    }
    private void OnClearPlaylistClick(object? sender, RoutedEventArgs e) => ClearPlaylist();
    private void OnPlaySelectedClick(object? sender, RoutedEventArgs e) => PlaySelected();
    private void OnRemoveSelectedClick(object? sender, RoutedEventArgs e) => RemoveSelected();
    private void OnPlaylistDoubleTapped(object? sender, TappedEventArgs e) => PlaySelected();
    private void OnMessageCloseClick(object? sender, RoutedEventArgs e) => HideMessage();

    private void OnMessageActionClick(object? sender, RoutedEventArgs e)
    {
        var action = _messageAction;
        HideMessage();
        action?.Invoke();
    }

    // ListBox focuses the next row without a navigation method, so its focus ring would stay hidden.
    private void OnPlaylistNavigated(object? sender, KeyEventArgs e)
    {
        if (!e.Handled || e.KeyModifiers != KeyModifiers.None ||
            e.Key is not (Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown))
            return;
        if (FocusManager?.GetFocusedElement() is not ListBoxItem row || !PlaylistList.IsKeyboardFocusWithin)
            return;
        FocusManager.ClearFocus();
        row.Focus(NavigationMethod.Directional);
    }

    private void OnPlaylistKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None)
            return;
        if (e.Key == Key.Enter)
            PlaySelected();
        else if (e.Key == Key.Delete)
            RemoveSelected();
        else
            return;
        e.Handled = true;
    }

    private void ShowSkipped(IReadOnlyList<string> skipped)
    {
        if (skipped.Count == 0)
            return;
        var name = Path.GetFileName(skipped[0].TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var text = skipped.Count > 1
            ? $"{skipped.Count} items could not be opened."
            : Directory.Exists(skipped[0])
                ? $"No media files in \"{name}\"."
                : $"Could not find \"{name}\".";
        ShowMessage(text, MessageKind.Error);
    }

    private void ShowMessage(string text, MessageKind kind, string? actionLabel = null, Action? action = null)
    {
        MessageText.Text = text;
        MessageBar.Classes.Set("error", kind == MessageKind.Error);
        MessageIcon.Data = IconGeometry(kind == MessageKind.Error ? "IconError" : "IconInfo");
        _messageAction = action;
        MessageActionButton.Content = actionLabel;
        MessageActionButton.IsVisible = action is not null;
        MessageBar.IsVisible = true;
        _messageTimer.Stop();
        if (kind == MessageKind.Info)
        {
            _messageTimer.Interval = TimeSpan.FromSeconds(action is null ? 3 : 8);
            _messageTimer.Start();
        }
    }

    private void HideMessage()
    {
        _messageTimer.Stop();
        _messageAction = null;
        MessageBar.IsVisible = false;
    }

    private bool Try(Action action, bool report = true)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception error)
        {
            if (report)
                ShowMessage(error.Message, MessageKind.Error);
            return false;
        }
    }

    private Geometry IconGeometry(string key) => (Geometry)this.FindResource(key)!;

    private static bool SamePath(string? left, string? right) =>
        left is not null && right is not null && string.Equals(left, right, PathComparison);

    internal static string FormatTime(long milliseconds, bool hours)
    {
        var seconds = Math.Max(0, milliseconds) / 1000;
        return hours
            ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
            : $"{seconds / 60}:{seconds % 60:00}";
    }

    internal static string FormatRate(float rate) => rate.ToString("0.##", CultureInfo.InvariantCulture) + "×";

    private enum MessageKind
    {
        Info,
        Error
    }

    private readonly record struct CompactRestore(PixelPoint Position, Size Size, WindowState State, bool PlaylistOpen);
}
