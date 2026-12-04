using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using No.Appearance;
using NoPlayer.App.Controls;
using NoPlayer.Core;

namespace NoPlayer.App;

// Repeat and shuffle, audio and subtitle delays, chapters, and the pointer on the video.
public partial class MainWindow
{
    private const long DelayStepMs = 50;
    private const long MaxDelayMs = 60_000;
    private const double SlimPlaylistWidth = 230;

    private bool _keyboardInput;
    private double _videoWheel;

    private Flyout SyncFlyout => (Flyout)FlyoutBase.GetAttachedFlyout(TracksButton)!;

    private bool IsSyncOpen => SyncFlyout.IsOpen;

    private void InitializePlayback(AppSettingsFile? settings)
    {
        InitializePlaybackSettings(settings);
        ShowPlaybackOrder();
        ShowDelays(new PlayerSnapshot());

        // Whether the last input was a key decides if a panel opens with its focus ring. Pop-ups route their input
        // through this window.
        AddHandler(KeyDownEvent, (_, _) => _keyboardInput = true, RoutingStrategies.Tunnel, true);
        AddHandler(PointerPressedEvent, (_, _) => _keyboardInput = false, RoutingStrategies.Tunnel, true);

        // Opening the steps moves focus to the first one, as Settings does; Esc closes them and returns to the button.
        SyncFlyout.Opened += (_, _) => FocusFirstSyncStep();
        SyncFlyout.Closed += (_, _) => RestartHideTimer();
        SyncPanel.AddHandler(KeyDownEvent, OnSyncKeyDown);

        // On the video, a double click switches full screen and the wheel changes the volume.
        VideoArea.DoubleTapped += OnVideoDoubleTapped;
        VideoArea.AddHandler(PointerWheelChangedEvent, OnVideoWheel);
    }

    private void OnShuffleClick(object? sender, RoutedEventArgs e) => ToggleShuffle(announce: false);

    private void OnRepeatClick(object? sender, RoutedEventArgs e) => CycleRepeat(announce: false);

    private void ToggleShuffle(bool announce)
    {
        _playlist.Shuffle = !_playlist.Shuffle;
        ShowPlaybackOrder();
        QueuePlaybackSave();
        if (announce)
            ShowMessage(_playlist.Shuffle ? "Shuffle on" : "Shuffle off", MessageKind.Info);
    }

    // Off, all, one, then off again.
    private void CycleRepeat(bool announce)
    {
        _playlist.Repeat = _playlist.Repeat switch
        {
            PlaylistRepeat.Off => PlaylistRepeat.All,
            PlaylistRepeat.All => PlaylistRepeat.One,
            _ => PlaylistRepeat.Off
        };
        ShowPlaybackOrder();
        QueuePlaybackSave();
        if (announce)
            ShowMessage(RepeatName(_playlist.Repeat), MessageKind.Info);
    }

    // The toggles show the playlist's order, also right after a click flipped them, and Previous and Next follow it.
    private void ShowPlaybackOrder()
    {
        ShuffleButton.IsChecked = _playlist.Shuffle;
        var repeat = _playlist.Repeat;
        RepeatButton.IsChecked = repeat != PlaylistRepeat.Off;
        RepeatIcon.Data = IconGeometry(repeat == PlaylistRepeat.One ? "IconRepeatOne" : "IconRepeat");
        AutomationProperties.SetName(RepeatButton, RepeatName(repeat));
        ToolTip.SetTip(RepeatButton, RepeatName(repeat) + " (R)");
        UpdateState();
    }

    private static string RepeatName(PlaylistRepeat repeat) => repeat switch
    {
        PlaylistRepeat.All => "Repeat all",
        PlaylistRepeat.One => "Repeat one",
        _ => "Repeat off"
    };

    private void OnSubtitleEarlierClick(object? sender, RoutedEventArgs e) => StepDelay(audio: false, -DelayStepMs, announce: false);
    private void OnSubtitleLaterClick(object? sender, RoutedEventArgs e) => StepDelay(audio: false, DelayStepMs, announce: false);
    private void OnAudioEarlierClick(object? sender, RoutedEventArgs e) => StepDelay(audio: true, -DelayStepMs, announce: false);
    private void OnAudioLaterClick(object? sender, RoutedEventArgs e) => StepDelay(audio: true, DelayStepMs, announce: false);

    private void OnResetSyncClick(object? sender, RoutedEventArgs e)
    {
        SetDelay(audio: false, 0);
        SetDelay(audio: true, 0);
    }

    // A key says the new delay in a banner that can reset it; the steps show it themselves.
    private void StepDelay(bool audio, long step, bool announce)
    {
        if (_loadedPath is null)
            return;
        var snapshot = _engine.Snapshot;
        var delay = Math.Clamp((audio ? snapshot.AudioDelayMs : snapshot.SubtitleDelayMs) + step, -MaxDelayMs, MaxDelayMs);
        if (!SetDelay(audio, delay) || !announce)
            return;
        var text = (audio ? "Audio delay " : "Subtitle delay ") + FormatDelay(delay);
        if (delay == 0)
            ShowMessage(text, MessageKind.Info);
        else
            ShowMessage(text, MessageKind.Info, "Reset", () => SetDelay(audio, 0));
    }

    private bool SetDelay(bool audio, long milliseconds) => Try(() =>
    {
        if (audio)
            _engine.SetAudioDelay(milliseconds);
        else
            _engine.SetSubtitleDelay(milliseconds);
    });

    private void ShowDelays(PlayerSnapshot snapshot)
    {
        ShowDelay(SubtitleDelayText, SubtitleEarlierButton, SubtitleLaterButton, snapshot.SubtitleDelayMs);
        ShowDelay(AudioDelayText, AudioEarlierButton, AudioLaterButton, snapshot.AudioDelayMs);
        ResetSyncButton.IsEnabled = snapshot.SubtitleDelayMs != 0 || snapshot.AudioDelayMs != 0;
    }

    private static void ShowDelay(TextBlock text, Button earlier, Button later, long delay)
    {
        text.Text = FormatDelay(delay);
        earlier.IsEnabled = delay > -MaxDelayMs;
        later.IsEnabled = delay < MaxDelayMs;
    }

    internal static string FormatDelay(long milliseconds) => milliseconds switch
    {
        0 => "0 ms",
        > 0 => "+" + milliseconds.ToString(CultureInfo.InvariantCulture) + " ms",
        _ => "\u2212" + (-milliseconds).ToString(CultureInfo.InvariantCulture) + " ms"
    };

    private void ShowSync()
    {
        if (!_closed && _loadedPath is not null && TracksButton.IsEffectivelyVisible)
            FlyoutBase.ShowAttachedFlyout(TracksButton);
    }

    private void FocusFirstSyncStep()
    {
        Button[] steps = [SubtitleEarlierButton, SubtitleLaterButton, AudioEarlierButton, AudioLaterButton];
        steps.FirstOrDefault(step => step.IsEffectivelyEnabled)?
            .Focus(_keyboardInput ? NavigationMethod.Tab : NavigationMethod.Pointer);
    }

    private void OnSyncKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || e.KeyModifiers != KeyModifiers.None)
            return;
        SyncFlyout.Hide();
        TracksButton.Focus(NavigationMethod.Tab);
        e.Handled = true;
    }

    // Keys typed in the steps belong to them, as in Settings.
    private bool IsInSync(object? source) => source is Visual visual && SyncPanel.IsVisualAncestorOf(visual);

    private static string ChaptersKey(PlayerSnapshot snapshot) =>
        snapshot.Chapters.Count == 0
            ? string.Empty
            : $"\n{snapshot.ChapterIndex}|" + string.Join("|", snapshot.Chapters.Select(chapter => $"{chapter.Id}:{chapter.Name}"));

    // Only media with chapters lists them: a submenu that marks the current chapter and goes to the one chosen.
    private void AddChapters(MenuFlyout menu, PlayerSnapshot snapshot)
    {
        var chapters = snapshot.Chapters;
        if (chapters.Count == 0)
            return;
        var list = new MenuItem { Header = "Chapters" };
        for (var i = 0; i < chapters.Count; i++)
        {
            var chapter = chapters[i];
            var item = new ChoiceMenuItem
            {
                Header = string.IsNullOrWhiteSpace(chapter.Name)
                    ? "Chapter " + (i + 1).ToString(CultureInfo.CurrentCulture)
                    : chapter.Name,
                GroupName = "Chapters",
                IsChecked = i == snapshot.ChapterIndex
            };
            item.Click += (_, _) => Seek(chapter.PositionMs);
            list.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(list);
    }

    // As F does: with media, or to leave full screen.
    private void OnVideoDoubleTapped(object? sender, TappedEventArgs e)
    {
        var fullscreen = WindowState == WindowState.FullScreen;
        if (_playlist.Count == 0 && !fullscreen)
            return;
        SetFullscreen(!fullscreen);
        e.Handled = true;
    }

    // One step per notch; the small steps of a touchpad add up to notches.
    private void OnVideoWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_playlist.Count == 0 || e.Delta.Y == 0)
            return;
        e.Handled = true;
        if (Math.Sign(e.Delta.Y) != Math.Sign(_videoWheel))
            _videoWheel = 0;
        _videoWheel += e.Delta.Y;
        var notches = (int)Math.Truncate(_videoWheel);
        if (notches == 0)
            return;
        _videoWheel -= notches;
        ChangeVolume(notches * VolumeStep);
        if (WindowState == WindowState.FullScreen)
            RevealControls();
    }
}
