using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using No.Appearance;
using NoPlayer.Core;
using Xunit;

namespace NoPlayer.App.Tests;

public sealed partial class MainWindowTests
{
    [AvaloniaFact]
    public void ChangingAppearanceKeepsPlaybackTracksPositionAndPlaylist()
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([session.CreateFile("first.mp4"), session.CreateFile("second.mkv")]);
        session.Engine.Seek(42_000);
        session.Engine.SetVolume(37);
        session.Engine.SetRate(1.5f);
        session.Engine.SetAudioTrack(2);
        session.Engine.SetSubtitleTrack(3);
        Flush();
        Click(Control<Button>(session.Window, "PlaylistButton"));
        var snapshot = session.Engine.Snapshot;
        var playlist = Control<ListBox>(session.Window, "PlaylistList");
        var selection = playlist.SelectedItem;

        session.Window.Backdrop.Preferred = false;
        session.Window.Backdrop.Preferred = true;
        Flush();

        Assert.Equal(snapshot, session.Engine.Snapshot);
        Assert.Single(session.Engine.OpenedPaths);
        Assert.Equal(2, playlist.ItemCount);
        Assert.Same(selection, playlist.SelectedItem);
        Assert.Equal(0, session.Engine.StopCalls);
        Assert.Equal(0, session.Engine.DisposeCalls);
        Assert.False(session.Window.Backdrop.IsActive); // Headless cannot supply native blur.
        Assert.DoesNotContain(WindowBackdrop.GlassClass, session.Window.Classes);
    }

    [AvaloniaFact]
    public void LocalFileOpensAndPlaybackButtonPausesAndResumes()
    {
        using var session = new WindowSession();
        var path = session.CreateFile("short clip 短片.mp4");

        session.Window.OpenFiles([path]);
        Flush();

        Assert.Equal(path, Assert.Single(session.Engine.OpenedPaths));
        Assert.True(session.Engine.Snapshot.IsPlaying);
        var play = Control<Button>(session.Window, "PlayPauseButton");
        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(play)));
        Click(play);
        Assert.Equal(1, session.Engine.PauseCalls);
        Assert.False(session.Engine.Snapshot.IsPlaying);
        Click(play);
        Assert.Equal(1, session.Engine.PlayCalls);
        Assert.True(session.Engine.Snapshot.IsPlaying);
        AssertBrandRow(session.Window, shown: true, file: Path.GetFileName(path));
        SaveScreenshot(session.Window, "playback-controls");
    }

    [AvaloniaFact]
    public void MissingFileDoesNotReachEngineAndAValidFileCanBeOpenedAfterwards()
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([Path.Combine(session.Directory, "missing.mp4")]);
        Flush();
        Assert.Empty(session.Engine.OpenedPaths);

        var path = session.CreateFile("valid.mp4");
        session.Window.OpenFiles([path]);
        Flush();

        Assert.Equal(path, Assert.Single(session.Engine.OpenedPaths));
        Assert.True(session.Engine.Snapshot.IsPlaying);
    }

    [AvaloniaFact]
    public void AnOpenFailureIsVisibleAndTheNextOpenRecovers()
    {
        using var session = new WindowSession();
        var path = session.CreateFile("valid.mp4");
        const string message = "This file is no longer available.";
        session.Engine.OpenException = new IOException(message);

        session.Window.OpenFiles([path]);
        Flush();

        AssertVisibleText(session.Window, message);
        SaveScreenshot(session.Window, "open-error");
        session.Engine.OpenException = null;
        session.Window.OpenFiles([path]);
        Flush();
        Assert.True(session.Engine.Snapshot.IsPlaying);
        Assert.DoesNotContain(session.Window.GetVisualDescendants().OfType<TextBlock>(),
            block => block.Text?.Contains(message, StringComparison.Ordinal) == true &&
                     block.IsVisible && block.GetVisualAncestors().All(ancestor => ancestor.IsVisible));
    }

    [AvaloniaFact]
    public async Task ABackgroundPlaybackErrorIsShownWithoutBreakingControls()
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([session.CreateFile("valid.mp4")]);
        Flush();
        const string message = "The video could not be decoded.";

        await Task.Run(() => session.Engine.RaiseError(message));
        Flush();

        AssertVisibleText(session.Window, message);
        session.Engine.Update(session.Engine.Snapshot with { PositionMs = 1_000 });
        Flush();
        AssertVisibleText(session.Window, message);
        SaveScreenshot(session.Window, "playback-error");
        Click(Control<Button>(session.Window, "PlayPauseButton"));
        Assert.False(session.Engine.Snapshot.IsPlaying);
    }

    [AvaloniaFact]
    public async Task ADecoderFailureRemovesThePlayingMarkerAndOpeningAnotherFileRestoresIt()
    {
        using var session = new WindowSession();
        var valid = session.CreateFile("valid.mp4");
        var broken = session.CreateFile("broken.mp4");
        session.Window.OpenFiles([valid, broken]);
        Flush();
        Click(Control<Button>(session.Window, "PlaylistButton"));
        var playlist = Control<ListBox>(session.Window, "PlaylistList");

        bool IsMarked(int index) => Assert.Single(
            Assert.IsType<ListBoxItem>(playlist.ContainerFromIndex(index))
                .GetVisualDescendants().OfType<Controls.Icon>()).IsVisible;

        Assert.True(IsMarked(0));
        Assert.False(IsMarked(1));
        Click(Control<Button>(session.Window, "NextButton"));
        Assert.Equal(broken, session.Engine.Snapshot.Path);
        session.Engine.Update(session.Engine.Snapshot with
        {
            IsPlaying = false,
            PositionMs = 0,
            DurationMs = 0
        });
        const string message = "The video could not be decoded.";
        await Task.Run(() => session.Engine.RaiseError(message));
        Flush();

        AssertVisibleText(session.Window, message);
        Assert.False(IsMarked(0));
        Assert.False(IsMarked(1));
        SaveScreenshot(session.Window, "failed-file-without-playing-marker");

        Click(Control<Button>(session.Window, "PreviousButton"));
        Assert.Equal(valid, session.Engine.Snapshot.Path);
        Assert.True(session.Engine.Snapshot.IsPlaying);
        Assert.True(IsMarked(0));
        Assert.False(IsMarked(1));
    }

    [AvaloniaFact]
    public void KeyboardCanMuteSeekAndLeaveFullscreen()
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([session.CreateFile("keyboard.mp4")]);
        Flush();
        session.Window.Focus();

        KeyTap(session.Window, PhysicalKey.M);
        Assert.True(session.Engine.Snapshot.IsMuted);
        KeyTap(session.Window, PhysicalKey.M);
        Assert.False(session.Engine.Snapshot.IsMuted);

        KeyTap(session.Window, PhysicalKey.ArrowRight);
        Assert.True(session.Engine.Snapshot.PositionMs > 0);
        KeyTap(session.Window, PhysicalKey.ArrowLeft);
        Assert.Equal(0, session.Engine.Snapshot.PositionMs);

        KeyTap(session.Window, PhysicalKey.F);
        Assert.Equal(WindowState.FullScreen, session.Window.WindowState);
        AssertBrandRow(session.Window, shown: false, file: "keyboard.mp4");
        SaveScreenshot(session.Window, "fullscreen");
        KeyTap(session.Window, PhysicalKey.Escape);
        Assert.Equal(WindowState.Normal, session.Window.WindowState);
        AssertBrandRow(session.Window, shown: true, file: "keyboard.mp4");
    }

    [AvaloniaTheory]
    [InlineData(480, 0.25f)]
    [InlineData(480, 1.75f)]
    [InlineData(600, 0.25f)]
    [InlineData(600, 1.75f)]
    [InlineData(620, 0.25f)]
    [InlineData(620, 1.75f)]
    [InlineData(640, 0.25f)]
    [InlineData(640, 1.75f)]
    public void LongerSpeedLabelsKeepTheUtilityGroupAwayFromPlayback(int width, float rate)
    {
        using var session = new WindowSession(new RestrictedBackdropPolicy());
        session.Window.OpenFiles([session.CreateFile("layout.mp4")]);
        session.Engine.SetRate(rate);
        session.Window.Width = width;
        session.Window.Height = 380;
        Flush();

        var next = WindowBounds(Control<Button>(session.Window, "NextButton"), session.Window);
        var speed = WindowBounds(Control<Button>(session.Window, "SpeedButton"), session.Window);
        var gap = speed.Left - next.Right;
        Assert.True(gap >= 7.99, $"Utility gap is {gap:F2} px at width {width}, speed {rate}×.");
        var play = WindowBounds(Control<Button>(session.Window, "PlayPauseButton"), session.Window);
        Assert.InRange(Math.Abs(play.Center.X - session.Window.ClientSize.Width / 2), 0, 1);
        var visible = AssertControlRowFits(session.Window, $"{width} px at {rate}×");
        Assert.Contains(visible, item => item.Name == "SettingsButton");
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.F, RawInputModifiers.None)]
    [InlineData(PhysicalKey.F11, RawInputModifiers.None)]
    [InlineData(PhysicalKey.Enter, RawInputModifiers.Alt)]
    public void FullscreenShortcutStillExitsAfterClearingThePlaylist(PhysicalKey exitKey, RawInputModifiers modifiers)
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([session.CreateFile("fullscreen.mp4")]);
        Flush();
        KeyTap(session.Window, PhysicalKey.F);
        Assert.Equal(WindowState.FullScreen, session.Window.WindowState);
        Click(Control<Button>(session.Window, "PlaylistButton"));
        Click(Control<Button>(session.Window, "ClearPlaylistButton"));
        Assert.True(Control<Button>(session.Window, "FullscreenButton").IsEffectivelyEnabled);

        KeyTap(session.Window, exitKey, modifiers);
        Assert.Equal(WindowState.Normal, session.Window.WindowState);
    }

    [AvaloniaFact]
    public void PlaylistButtonsAndKeyboardNavigateTheOpenedFiles()
    {
        using var session = new WindowSession();
        var first = session.CreateFile("first.mp4");
        var second = session.CreateFile("second.mkv");
        session.Window.OpenFiles([first, second]);
        Flush();

        Click(Control<Button>(session.Window, "NextButton"));
        Assert.Equal(second, session.Engine.Snapshot.Path);
        KeyTap(session.Window, PhysicalKey.P);
        Assert.Equal(first, session.Engine.Snapshot.Path);
        Assert.Equal(new[] { first, second, first }, session.Engine.OpenedPaths);

        Click(Control<Button>(session.Window, "PlaylistButton"));
        var playlist = Control<ListBox>(session.Window, "PlaylistList");
        Assert.Equal(2, playlist.Items.Count);
        Click(Control<Button>(session.Window, "ClearPlaylistButton"));
        Assert.Empty(playlist.Items);
        Assert.True(session.Engine.StopCalls > 0);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClearingAndUndoingThePlaylistRestoresPlayableFilesAndTheCurrentItem(bool currentFileWasRemoved)
    {
        using var session = new WindowSession();
        var first = session.CreateFile("first.mp4");
        var second = session.CreateFile("second.mp4");
        var third = session.CreateFile("third.mp4");
        session.Window.OpenFiles([first, second, third]);
        Flush();
        Click(Control<Button>(session.Window, "NextButton"));
        Assert.Equal(second, session.Engine.Snapshot.Path);
        Click(Control<Button>(session.Window, "PlaylistButton"));
        Click(Control<Button>(session.Window, "ClearPlaylistButton"));
        var list = Control<ListBox>(session.Window, "PlaylistList");
        Assert.Empty(list.Items);
        Assert.False(session.Engine.Snapshot.IsPlaying);
        if (currentFileWasRemoved)
            File.Delete(second);

        Click(Control<Button>(session.Window, "MessageActionButton"));
        Assert.Equal(currentFileWasRemoved ? 2 : 3, list.Items.Count);
        Assert.False(session.Engine.Snapshot.IsPlaying);
        Click(Control<Button>(session.Window, "PlayPauseButton"));
        Assert.Equal(currentFileWasRemoved ? first : second, session.Engine.Snapshot.Path);
        Assert.True(session.Engine.Snapshot.IsPlaying);
    }

    [AvaloniaFact]
    public void ChangingPlaybackKeepsPlaylistKeyboardFocusAndArrowKeysDoNotChangeVolume()
    {
        using var session = new WindowSession();
        var first = session.CreateFile("first.mp4");
        var second = session.CreateFile("second.mp4");
        var third = session.CreateFile("third.mp4");
        session.Window.OpenFiles([first, second, third]);
        Flush();
        Click(Control<Button>(session.Window, "PlaylistButton"));
        var playlist = Control<ListBox>(session.Window, "PlaylistList");
        Click(Assert.IsType<ListBoxItem>(playlist.ContainerFromIndex(0)));
        Assert.True(playlist.IsKeyboardFocusWithin);
        var volume = session.Engine.Snapshot.Volume;

        KeyTap(session.Window, PhysicalKey.N);
        Assert.Equal(second, session.Engine.Snapshot.Path);
        Assert.True(playlist.IsKeyboardFocusWithin);
        var selected = playlist.SelectedIndex;
        KeyTap(session.Window, PhysicalKey.ArrowDown);
        Assert.Equal(Math.Min(selected + 1, playlist.ItemCount - 1), playlist.SelectedIndex);
        Assert.Equal(volume, session.Engine.Snapshot.Volume);

        KeyTap(session.Window, PhysicalKey.P);
        Assert.Equal(first, session.Engine.Snapshot.Path);
        Assert.True(playlist.IsKeyboardFocusWithin);
        selected = playlist.SelectedIndex;
        KeyTap(session.Window, PhysicalKey.ArrowUp);
        Assert.Equal(Math.Max(0, selected - 1), playlist.SelectedIndex);
        Assert.Equal(volume, session.Engine.Snapshot.Volume);
    }

    [AvaloniaFact]
    public void AFolderOpensItsMediaFilesInNaturalOrder()
    {
        using var session = new WindowSession();
        var later = session.CreateFile("Episode 10.mp4");
        var first = session.CreateFile("Episode 2.mp4");
        session.CreateFile("notes.txt");

        session.Window.OpenFiles([session.Directory]);
        Flush();

        Assert.Equal(first, session.Engine.Snapshot.Path);
        Click(Control<Button>(session.Window, "NextButton"));
        Assert.Equal(later, session.Engine.Snapshot.Path);
        Assert.Equal(2, Control<ListBox>(session.Window, "PlaylistList").Items.Count);
    }

    [AvaloniaFact]
    public void OpeningASubtitleAddsItToTheCurrentMedia()
    {
        using var session = new WindowSession();
        var media = session.CreateFile("subtitles.mp4");
        var subtitle = session.CreateFile("captions.srt");
        session.Window.OpenFiles([media]);
        Flush();

        session.Window.OpenFiles([subtitle]);
        Flush();

        Assert.Equal(subtitle, Assert.Single(session.Engine.SubtitlePaths));
        Assert.Equal(media, session.Engine.Snapshot.Path);
        Assert.Single(session.Engine.OpenedPaths);
    }

    [AvaloniaFact]
    public void SavedPlaybackResumesAndStartOverReturnsToTheBeginning()
    {
        using var session = new WindowSession();
        var media = session.CreateFile("resume.mp4");
        session.History.Save(media, 30_000, 120_000);

        session.Window.OpenFiles([media]);
        Flush();

        Assert.Equal(30_000, session.Engine.Snapshot.PositionMs);
        AssertVisibleText(session.Window, "Resumed at 0:30");
        SaveScreenshot(session.Window, "resume-message");
        Click(Control<Button>(session.Window, "MessageActionButton"));
        Assert.Equal(0, session.Engine.Snapshot.PositionMs);
        Assert.Equal(new long[] { 30_000, 0 }, session.Engine.SeekPositions);
    }

    [AvaloniaFact]
    public void SpacePausesAndResumesThroughTheKeyboard()
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([session.CreateFile("space.mp4")]);
        Flush();
        session.Window.Focus();

        KeyTap(session.Window, PhysicalKey.Space);
        Assert.False(session.Engine.Snapshot.IsPlaying);
        KeyTap(session.Window, PhysicalKey.Space);
        Assert.True(session.Engine.Snapshot.IsPlaying);
    }

    [AvaloniaTheory]
    [InlineData("PlayPauseButton")]
    [InlineData("FullscreenButton")]
    [InlineData("PlaylistButton")]
    public void SpaceOnAFocusedButtonOnlyTogglesPlayback(string controlName)
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([session.CreateFile("focused-space.mp4")]);
        Flush();
        var button = Control<Button>(session.Window, controlName);
        Assert.True(button.Focus());
        Assert.True(button.IsFocused);
        var state = session.Window.WindowState;
        var playlist = Control<Border>(session.Window, "PlaylistPanel");
        var playlistVisible = playlist.IsVisible;

        session.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Flush();
        Assert.False(session.Engine.Snapshot.IsPlaying);
        Assert.Equal(1, session.Engine.PauseCalls);
        session.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Flush();

        Assert.False(session.Engine.Snapshot.IsPlaying);
        Assert.Equal(1, session.Engine.PauseCalls);
        Assert.Equal(0, session.Engine.PlayCalls);
        Assert.Equal(state, session.Window.WindowState);
        Assert.Equal(playlistVisible, playlist.IsVisible);

        KeyTap(session.Window, PhysicalKey.Space);
        Assert.True(session.Engine.Snapshot.IsPlaying);
        Assert.Equal(1, session.Engine.PlayCalls);
        Assert.Equal(1, session.Engine.PauseCalls);
        Assert.Equal(state, session.Window.WindowState);
        Assert.Equal(playlistVisible, playlist.IsVisible);
    }

    [AvaloniaFact]
    public void HoldingSpaceOnThePlaybackButtonOnlyTogglesOnce()
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([session.CreateFile("held-space.mp4")]);
        Flush();
        Assert.True(Control<Button>(session.Window, "PlayPauseButton").Focus());

        session.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        session.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        session.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Flush();

        Assert.False(session.Engine.Snapshot.IsPlaying);
        Assert.Equal(1, session.Engine.PauseCalls);
        Assert.Equal(0, session.Engine.PlayCalls);
        KeyTap(session.Window, PhysicalKey.Space);
        Assert.True(session.Engine.Snapshot.IsPlaying);
        Assert.Equal(1, session.Engine.PlayCalls);
    }

    [AvaloniaFact]
    public void VolumeSliderAndMuteButtonControlTheEngine()
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([session.CreateFile("volume.mp4")]);
        Flush();

        Control<Slider>(session.Window, "VolumeSlider").Value = 37;
        Flush();
        Assert.Equal(37, session.Engine.Snapshot.Volume);
        Click(Control<Button>(session.Window, "MuteButton"));
        Assert.True(session.Engine.Snapshot.IsMuted);
        Click(Control<Button>(session.Window, "MuteButton"));
        Assert.False(session.Engine.Snapshot.IsMuted);
    }

    [AvaloniaFact]
    public void RoundedVolumeTrackRemainsClickableOverItsFilledPart()
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([session.CreateFile("volume-click.mp4")]);
        session.Engine.SetVolume(100);
        Flush();
        var slider = Control<Slider>(session.Window, "VolumeSlider");
        var point = slider.TranslatePoint(new Point(slider.Bounds.Width / 2, slider.Bounds.Height / 2), session.Window);
        Assert.NotNull(point);

        session.Window.MouseDown(point.Value, MouseButton.Left);
        session.Window.MouseUp(point.Value, MouseButton.Left);
        Flush();

        Assert.InRange(session.Engine.Snapshot.Volume, 45, 55);
        Assert.False(session.Engine.Snapshot.IsMuted);
    }

    [AvaloniaFact]
    public void ClickingTheSeekBarSeeksWithinTheMedia()
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([session.CreateFile("seek.mp4")]);
        Flush();
        var seek = Control<Slider>(session.Window, "SeekSlider");
        var origin = seek.TranslatePoint(default, session.Window);
        Assert.NotNull(origin);
        var point = origin.Value + new Vector(seek.Bounds.Width * 0.7, seek.Bounds.Height * 0.5);

        session.Window.MouseDown(point, MouseButton.Left);
        session.Window.MouseUp(point, MouseButton.Left);
        Flush();

        Assert.NotEmpty(session.Engine.SeekPositions);
        Assert.InRange(session.Engine.Snapshot.PositionMs, 60_000, 105_000);
    }

    [AvaloniaFact]
    public void KeyboardChangesSpeedAndCyclesAvailableTracks()
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([session.CreateFile("tracks.mp4")]);
        Flush();
        session.Window.Focus();

        KeyTap(session.Window, PhysicalKey.BracketRight);
        Assert.True(session.Engine.Snapshot.Rate > 1);
        KeyTap(session.Window, PhysicalKey.Equal);
        Assert.Equal(1, session.Engine.Snapshot.Rate);
        KeyTap(session.Window, PhysicalKey.B);
        Assert.Equal(2, session.Engine.Snapshot.AudioTrackId);
        KeyTap(session.Window, PhysicalKey.V);
        Assert.Equal(3, session.Engine.Snapshot.SubtitleTrackId);
        KeyTap(session.Window, PhysicalKey.V);
        Assert.Equal(-1, session.Engine.Snapshot.SubtitleTrackId);
    }

    [AvaloniaFact]
    public void TrackMenuRendersAndClickingOptionsUpdatesTheEngineAndAccessibleSelection()
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([session.CreateFile("track-menu.mp4")]);
        Flush();
        var button = Control<Button>(session.Window, "TracksButton");

        Click(button);
        var items = VisibleMenuItems(button);
        Assert.Equal(new[] { "Audio", "English", "Commentary", "Subtitles", "Off", "English", "Add subtitle file…", "Adjust sync…" },
            items.Select(item => item.Header?.ToString()));
        Assert.Equal(ToggleState.On, MenuChoiceState(items, "Audio", "English"));
        Assert.Equal(ToggleState.Off, MenuChoiceState(items, "Audio", "Commentary"));
        Assert.Equal(ToggleState.On, MenuChoiceState(items, "Subtitles", "Off"));

        Click(items.Single(item => item.GroupName == "Audio" && Equals(item.Header, "Commentary")));
        Assert.Equal(2, session.Engine.Snapshot.AudioTrackId);
        Click(button);
        items = VisibleMenuItems(button);
        Assert.Equal(ToggleState.On, MenuChoiceState(items, "Audio", "Commentary"));
        Assert.Equal(ToggleState.Off, MenuChoiceState(items, "Audio", "English"));

        Click(items.Single(item => item.GroupName == "Subtitles" && Equals(item.Header, "English")));
        Assert.Equal(3, session.Engine.Snapshot.SubtitleTrackId);
        Click(button);
        items = VisibleMenuItems(button);
        Assert.Equal(ToggleState.On, MenuChoiceState(items, "Subtitles", "English"));
        Assert.Equal(ToggleState.Off, MenuChoiceState(items, "Subtitles", "Off"));
        Click(items.Single(item => item.GroupName == "Subtitles" && Equals(item.Header, "Off")));
        Assert.Equal(-1, session.Engine.Snapshot.SubtitleTrackId);
    }

    [AvaloniaFact]
    public void SpeedMenuRendersAndRetainsTheSelectedRateWhenReopened()
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([session.CreateFile("speed-menu.mp4")]);
        Flush();
        var button = Control<Button>(session.Window, "SpeedButton");

        Click(button);
        var items = VisibleMenuItems(button);
        Assert.Contains(items, item => Equals(item.Header, "1× (normal)"));
        var faster = Assert.Single(items, item => item.Tag is float rate && rate == 1.5f);
        Click(faster);
        Assert.Equal(1.5f, session.Engine.Snapshot.Rate);
        Click(button);
        items = VisibleMenuItems(button);
        Assert.Equal(ToggleState.On, MenuChoiceState(items, "Speed", "1.5×"));
        Assert.Equal(ToggleState.Off, MenuChoiceState(items, "Speed", "1× (normal)"));
        Assert.IsType<MenuFlyout>(button.Flyout).Hide();
        Flush();
    }

    [AvaloniaFact]
    public void SettingsHoldsGlassControlsAndTheShortcuts()
    {
        // A system restriction disables intensity while leaving the style choice available.
        using var session = new WindowSession(new RestrictedBackdropPolicy());
        session.Window.Width = session.Window.MinWidth;
        session.Window.Height = session.Window.MinHeight;
        session.Window.OpenFiles([session.CreateFile("settings.mp4")]);
        Flush();
        var button = Control<Button>(session.Window, "SettingsButton");
        Assert.Equal("Settings", AutomationProperties.GetName(button));

        Click(button);
        var flyout = Assert.IsType<Flyout>(button.Flyout);
        Assert.True(flyout.IsOpen);
        var frost = Control<Slider>(session.Window, "GlassStrengthSlider");
        var style = Control<RadioButton>(session.Window, "GlassFrostedChoice");
        var reason = Control<TextBlock>(session.Window, "FrostedGlassReason");
        var shortcuts = Control<Button>(session.Window, "SettingsShortcutsButton");
        foreach (var row in new Avalonia.Controls.Control[] { frost, reason, shortcuts })
        {
            Assert.NotNull(TopLevel.GetTopLevel(row));
            Assert.True(row.IsVisible && row.GetVisualAncestors().All(ancestor => ancestor.IsVisible),
                $"{row.Name} is hidden in Settings.");
            Assert.True(row.Bounds.Width > 0 && row.Bounds.Height > 0, $"{row.Name} has no usable bounds.");
        }
        Assert.Equal("Glass strength", AutomationProperties.GetName(frost));
        Assert.Equal("Keyboard shortcuts", AutomationProperties.GetName(shortcuts));
        // Settings rows are 36 tall, as in the shared settings panels; menus and the playlist keep their own heights.
        Assert.Equal(36, shortcuts.Bounds.Height, 1);
        Assert.Equal(36, Control<ToggleButton>(session.Window, "AdvancedButton").Bounds.Height, 1);
        Assert.False(frost.IsEnabled);
        Assert.Contains("contrast", reason.Text ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.True(style.IsEnabled);
        Assert.True(style.IsFocused, "Opening Settings did not focus the selected glass style.");
        Assert.True(session.Window.Backdrop.Preferred);
        // On Windows the flyout is a window of its own; the headless host keeps it in the window's overlay.
        // Either way every row lies inside the surface that shows it.
        var popup = TopLevel.GetTopLevel(frost);
        Assert.NotNull(popup);
        foreach (var row in new Avalonia.Controls.Control[] { frost, reason, shortcuts })
        {
            var origin = row.TranslatePoint(default, popup);
            Assert.NotNull(origin);
            Assert.InRange(origin.Value.X, -0.5, popup.ClientSize.Width - row.Bounds.Width + 0.5);
            Assert.InRange(origin.Value.Y, -0.5, popup.ClientSize.Height - row.Bounds.Height + 0.5);
        }
        SaveScreenshot(popup, "settings-restricted");

        // Escape closes the flyout from its focused row.
        KeyTap(popup, PhysicalKey.Escape);
        Assert.False(flyout.IsOpen);

        Click(button);
        Click(shortcuts);
        Assert.False(flyout.IsOpen);
        var dialog = Assert.Single(session.Window.OwnedWindows.OfType<ShortcutsWindow>());
        dialog.Close();
        Flush();
    }

    [AvaloniaFact]
    public void AdvancedOpensCollapsedAndEachIconSwatchAppliesAtOnce()
    {
        var settings = new MemoryIconSettings();
        using var session = new WindowSession(iconSettings: settings);
        var window = session.Window;
        Assert.Equal(AppIconStyle.Simple, window.IconStyle);
        AssertIconShown(window, AppIconStyle.Simple);

        var flyout = OpenSettings(window);
        var advanced = Control<ToggleButton>(window, "AdvancedButton");
        var rows = Control<StackPanel>(window, "AdvancedRows");
        Assert.Equal("Advanced", AutomationProperties.GetName(advanced));
        Assert.False(advanced.IsChecked);
        Assert.False(rows.IsVisible);

        Click(advanced);
        Assert.True(rows.IsVisible);
        Assert.Equal(36, advanced.Bounds.Height, 1);
        // The icon row is as tall as its 40 px swatches with 4 above and below.
        var iconRow = Assert.IsType<Grid>(rows.Children[0]);
        Assert.Equal(40, iconRow.Bounds.Height, 1);
        Assert.Equal(48, iconRow.Bounds.Height + iconRow.Margin.Top + iconRow.Margin.Bottom, 1);
        var swatches = IconSwatches(window);
        Assert.Equal(["Simple", "Dot", "Pixel"], swatches.Select(AutomationProperties.GetName));
        Assert.Equal(["Simple", "Dot", "Pixel"], swatches.Select(swatch => ToolTip.GetTip(swatch) as string));
        foreach (var swatch in swatches)
        {
            Assert.True(swatch.IsEffectivelyVisible, $"{swatch.Name} is hidden.");
            Assert.Equal(new Size(40, 40), swatch.Bounds.Size);
            var image = Assert.IsType<Image>(swatch.Content);
            Assert.Equal(new Size(32, 32), image.Bounds.Size);
            // The frame drawn for 32 px at the tests' 100 %, not the largest scaled down.
            Assert.True(image.Source is Bitmap { PixelSize.Width: 32 }, $"{swatch.Name} does not show its 32 px frame.");
        }
        // The swatches end inside the panel, beside their label.
        var panel = Control<StackPanel>(window, "SettingsPanel");
        var popup = TopLevel.GetTopLevel(panel)!;
        var panelRight = panel.TranslatePoint(new Point(panel.Bounds.Width, 0), popup)!.Value.X;
        Assert.True(swatches[2].TranslatePoint(new Point(40, 0), popup)!.Value.X <= panelRight + 0.5);

        Click(swatches[1]);
        Assert.Equal(AppIconStyle.Dot, window.IconStyle);
        Assert.Equal([AppIconStyle.Dot], settings.Saves);
        AssertIconShown(window, AppIconStyle.Dot);
        SaveScreenshot(popup, "settings-icon-dot");

        Click(swatches[2]);
        Assert.Equal(AppIconStyle.Pixel, window.IconStyle);
        AssertIconShown(window, AppIconStyle.Pixel);
        // Choosing the current icon again saves nothing.
        Click(swatches[2]);
        Assert.Equal([AppIconStyle.Dot, AppIconStyle.Pixel], settings.Saves);
        Assert.True(flyout.IsOpen);

        flyout.Hide();
        Flush();
        OpenSettings(window);
        Assert.False(advanced.IsChecked);
        Assert.False(rows.IsVisible);
        flyout.Hide();
        Flush();
    }

    [AvaloniaFact]
    public void ExpandingAdvancedKeepsSettingsAnchoredAboveItsButton()
    {
        using var session = new WindowSession(iconSettings: new MemoryIconSettings());
        var window = session.Window;
        OpenSettings(window);
        var panel = Control<StackPanel>(window, "SettingsPanel");
        var button = Control<Button>(window, "SettingsButton");
        double PanelBottom() => panel.TranslatePoint(new Point(0, panel.Bounds.Height), window)!.Value.Y;
        var before = PanelBottom();
        var buttonTop = WindowBounds(button, window).Top;
        Assert.True(before <= buttonTop + 0.5, "Settings covers its button.");

        Click(Control<ToggleButton>(window, "AdvancedButton"));

        // Settings opens upward from the control row, so it grows upward and keeps its bottom edge.
        Assert.InRange(PanelBottom(), before - 0.5, before + 0.5);
        Assert.True(panel.TranslatePoint(default, window)!.Value.Y >= -0.5, "Advanced pushes Settings off the window.");
    }

    [AvaloniaFact]
    public void IconSwatchesTakeTabOnceAndArrowKeysChooseWithoutPlayerShortcuts()
    {
        var settings = new MemoryIconSettings(AppIconStyle.Dot);
        using var session = new WindowSession(iconSettings: settings);
        var window = session.Window;
        window.OpenFiles([session.CreateFile("keys.mp4")]);
        Flush();
        var seeks = session.Engine.SeekPositions.Count;
        var pauses = session.Engine.PauseCalls;
        OpenSettings(window);
        var advanced = Control<ToggleButton>(window, "AdvancedButton");
        Click(advanced);
        var swatches = IconSwatches(window);
        var popup = TopLevel.GetTopLevel(advanced)!;

        // Tab enters the group at the chosen swatch.
        advanced.Focus(NavigationMethod.Tab);
        KeyTap(popup, PhysicalKey.Tab);
        Assert.True(swatches[1].IsFocused, "Tab did not enter the icon choice at the chosen swatch.");
        Assert.Equal([false, true, false], swatches.Select(swatch => swatch.IsTabStop));

        KeyTap(popup, PhysicalKey.ArrowRight);
        Assert.Equal(AppIconStyle.Pixel, window.IconStyle);
        Assert.True(swatches[2].IsFocused);
        KeyTap(popup, PhysicalKey.ArrowRight);
        Assert.Equal(AppIconStyle.Simple, window.IconStyle);
        Assert.True(swatches[0].IsFocused);
        KeyTap(popup, PhysicalKey.ArrowUp);
        Assert.Equal(AppIconStyle.Pixel, window.IconStyle);
        KeyTap(popup, PhysicalKey.ArrowLeft);
        Assert.Equal(AppIconStyle.Dot, window.IconStyle);
        Assert.Equal([false, true, false], swatches.Select(swatch => swatch.IsTabStop));
        KeyTap(popup, PhysicalKey.Space);
        KeyTap(popup, PhysicalKey.Enter);
        Assert.Equal(AppIconStyle.Dot, window.IconStyle);
        Assert.Equal([AppIconStyle.Pixel, AppIconStyle.Simple, AppIconStyle.Pixel, AppIconStyle.Dot], settings.Saves);

        // Keys typed in Settings never seek or pause playback.
        Assert.Equal(seeks, session.Engine.SeekPositions.Count);
        Assert.Equal(pauses, session.Engine.PauseCalls);
        Assert.True(session.Engine.Snapshot.IsPlaying);
    }

    [AvaloniaFact]
    public void AFailedIconSaveKeepsThePreviousIconAndSaysSoUntilASaveSucceeds()
    {
        var settings = new MemoryIconSettings { Fail = true };
        using var session = new WindowSession(iconSettings: settings);
        var window = session.Window;
        OpenSettings(window);
        Click(Control<ToggleButton>(window, "AdvancedButton"));
        var swatches = IconSwatches(window);
        var error = Control<TextBlock>(window, "IconSaveError");
        Assert.False(error.IsVisible);

        Click(swatches[1]);

        Assert.Equal(AppIconStyle.Simple, window.IconStyle);
        AssertIconShown(window, AppIconStyle.Simple);
        Assert.True(error.IsEffectivelyVisible);
        Assert.False(string.IsNullOrWhiteSpace(error.Text));
        Assert.Contains("critical", error.Classes);

        settings.Fail = false;
        Click(swatches[2]);
        Assert.Equal(AppIconStyle.Pixel, window.IconStyle);
        AssertIconShown(window, AppIconStyle.Pixel);
        Assert.False(error.IsVisible);
    }

    [AvaloniaFact]
    public void TheIconChoiceSurvivesARestartAndAFrostedGlassSave()
    {
        var directory = Path.Combine(Path.GetTempPath(), "NoPlayer icon " + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "settings.json");
        try
        {
            var file = new AppSettingsFile(path);
            using (var session = new WindowSession(iconSettings: new AppIconSettingsFile(file),
                       backdropSettings: new BackdropSettingsFile(file)))
            {
                OpenSettings(session.Window);
                Click(Control<ToggleButton>(session.Window, "AdvancedButton"));
                Click(IconSwatches(session.Window)[1]);
                session.Window.Backdrop.Preferred = false;
                Flush();
            }

            using (var saved = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path)))
            {
                Assert.Equal("dot", saved.RootElement.GetProperty("iconStyle").GetString());
                Assert.Equal(0, saved.RootElement.GetProperty("glassIntensity").GetInt32());
            }

            var reopened = new AppSettingsFile(path);
            using var restarted = new WindowSession(iconSettings: new AppIconSettingsFile(reopened),
                backdropSettings: new BackdropSettingsFile(reopened));
            Assert.Equal(AppIconStyle.Dot, restarted.Window.IconStyle);
            AssertIconShown(restarted.Window, AppIconStyle.Dot);
            Assert.False(restarted.Window.Backdrop.Preferred);
        }
        finally
        {
            if (System.IO.Directory.Exists(directory))
                System.IO.Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData("{\"iconStyle\":\"rainbow\",\"frostedGlass\":false}")]
    [InlineData("{\"iconStyle\":\"\"}")]
    [InlineData("{\"iconStyle\":3}")]
    [InlineData("broken json")]
    public void AnUnknownIconStyleShowsSimpleAndLeavesTheFileAsItIs(string contents)
    {
        var directory = Path.Combine(Path.GetTempPath(), "NoPlayer icon " + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "settings.json");
        System.IO.Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(path, contents);
            var file = new AppSettingsFile(path);
            using (var session = new WindowSession(iconSettings: new AppIconSettingsFile(file),
                       backdropSettings: new BackdropSettingsFile(file)))
            {
                Assert.Equal(AppIconStyle.Simple, session.Window.IconStyle);
                AssertIconShown(session.Window, AppIconStyle.Simple);
            }
            Assert.Equal(contents, File.ReadAllText(path));
        }
        finally
        {
            System.IO.Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaFact]
    public void SettingsAndTheIconChoiceStayReachableWhereFrostedGlassCannotWork()
    {
        using var session = new WindowSession(new UnsupportedBackdropPolicy(), new MemoryIconSettings());
        var window = session.Window;
        var flyout = OpenSettings(window);
        Assert.True(flyout.IsOpen);
        Assert.True(Control<StackPanel>(window, "FrostedGlassGroup").IsVisible);
        Assert.False(Control<Slider>(window, "GlassStrengthSlider").IsEnabled);
        Assert.True(Control<RadioButton>(window, "GlassLiquidChoice").IsEnabled);
        var advanced = Control<ToggleButton>(window, "AdvancedButton");
        Assert.True(advanced.IsEffectivelyVisible);
        Click(advanced);
        Click(IconSwatches(window)[2]);
        Assert.Equal(AppIconStyle.Pixel, window.IconStyle);
    }

    [AvaloniaFact]
    public void TheShortcutsWindowShowsTheChosenIcon()
    {
        using var session = new WindowSession(iconSettings: new MemoryIconSettings(AppIconStyle.Pixel));
        KeyTap(session.Window, PhysicalKey.F1);
        var dialog = Assert.Single(session.Window.OwnedWindows.OfType<ShortcutsWindow>());
        Assert.Same(AppIcons.Assets.GetWindowIcon(AppIconStyle.Pixel), dialog.Icon);
        dialog.Close();
        Flush();
    }

    // On a screen with another scaling the brand row and the swatches take the frames drawn for it, and the icon of a
    // drawn title bar, which the brand row replaces, stays hidden.
    [AvaloniaFact]
    public void TheBrandRowAndTheSwatchesTakeTheFramesForANewScaling()
    {
        var force = WindowCorners.ForceAppFrame;
        WindowCorners.ForceAppFrame = true;
        try
        {
            using var session = new WindowSession(iconSettings: new MemoryIconSettings());
            var window = session.Window;
            OpenSettings(window);
            Click(Control<ToggleButton>(window, "AdvancedButton"));
            No.Appearance.Tests.ScreenScaling.Set(window, 1.5);
            Flush();
            Assert.True(Control<Image>(window, "BrandIcon").Source is Bitmap { PixelSize.Width: 33 }, "The brand icon is not its 33 px frame.");
            foreach (var swatch in IconSwatches(window))
                Assert.True(Assert.IsType<Image>(swatch.Content).Source is Bitmap { PixelSize.Width: 48 }, $"{swatch.Name} is not its 48 px frame.");
            var titleIcon = Assert.Single(window.GetVisualDescendants().OfType<Image>(), image => image.Name == "PART_Icon");
            Assert.False(titleIcon.IsVisible);
        }
        finally
        {
            WindowCorners.ForceAppFrame = force;
        }
    }

    // Each icon is one ICO with every frame Windows asks for, 256 last as PNG, generated from the shared SVGs.
    [AvaloniaFact]
    public void EachIconStyleHasTheWindowsFramesAndA256Frame()
    {
        foreach (var style in AppIconStyles.All)
        {
            var name = AppIconStyles.Key(style);
            Assert.Equal(new Uri($"avares://NoPlayer/Assets/AppIcons/noplayer-{name}.ico"), AppIcons.Assets.GetUri(style));
            using var stream = Avalonia.Platform.AssetLoader.Open(AppIcons.Assets.GetUri(style));
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var bytes = memory.ToArray();
            Assert.Equal(1, BitConverter.ToUInt16(bytes, 2));
            var count = BitConverter.ToUInt16(bytes, 4);
            var sizes = Enumerable.Range(0, count).Select(i => bytes[6 + 16 * i] == 0 ? 256 : bytes[6 + 16 * i]).ToArray();
            Assert.Equal([16, 20, 22, 24, 28, 32, 33, 40, 44, 48, 64, 256], sizes.Order());
            // Images take the frame drawn for their size on the screen: the brand row at 125 %, and past 64 px the 256.
            Assert.Equal(new PixelSize(28, 28), AppIcons.Assets.GetBitmap(style, 22, 1.25).PixelSize);
            Assert.Equal(new PixelSize(256, 256), AppIcons.Assets.GetBitmap(style, 40, 2).PixelSize);
            Assert.NotNull(AppIcons.Assets.GetWindowIcon(style));
        }
    }

    [AvaloniaFact]
    public void CompactModeCanBeEnabledAndDisabled()
    {
        using var session = new WindowSession();
        Click(Control<Button>(session.Window, "CompactButton"));
        Assert.True(session.Window.Topmost);
        AssertBrandRow(session.Window, shown: false);
        Click(Control<Button>(session.Window, "CompactButton"));
        Assert.False(session.Window.Topmost);
        AssertBrandRow(session.Window, shown: true);
    }

    [AvaloniaFact]
    public void EssentialControlsFitAndHaveAccessibleNamesAtMinimumWindowSize()
    {
        using var session = new WindowSession();
        session.Window.Width = session.Window.MinWidth;
        session.Window.Height = session.Window.MinHeight;
        session.Window.OpenFiles([session.CreateFile("small-window.mp4")]);
        Flush();

        foreach (var name in new[]
                 {
                     "PlayPauseButton", "PreviousButton", "NextButton", "MuteButton",
                     "SeekSlider", "SpeedButton", "TracksButton",
                     "PlaylistButton", "CompactButton", "FullscreenButton", "SettingsButton"
                 })
        {
            var control = Control<Avalonia.Controls.Control>(session.Window, name);
            var origin = control.TranslatePoint(default, session.Window);
            Assert.NotNull(origin);
            Assert.True(control.IsVisible && control.GetVisualAncestors().All(ancestor => ancestor.IsVisible),
                $"{name} is hidden at the minimum window size.");
            Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0, $"{name} has no usable bounds.");
            Assert.InRange(origin.Value.X, 0, session.Window.ClientSize.Width - control.Bounds.Width);
            Assert.InRange(origin.Value.Y, 0, session.Window.ClientSize.Height - control.Bounds.Height);
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)), $"{name} has no accessible name.");
        }
        var volume = session.Engine.Snapshot.Volume;
        session.Window.Focus();
        KeyTap(session.Window, PhysicalKey.ArrowDown);
        Assert.Equal(Math.Max(0, volume - 5), session.Engine.Snapshot.Volume);
        SaveScreenshot(session.Window, "minimum-window");
    }

    // At the minimum size the brand row, an error bar and the control bar leave the video area the least room;
    // the empty state's actions still sit inside it, clear of all three.
    [AvaloniaTheory]
    [InlineData(null, "empty")]
    [InlineData("missing.mp4", "open-error")]
    [InlineData("A deliberately long file name for checking a wrapped error 视频.mp4", "open-error-long")]
    public void EmptyStateActionsFitTheVideoAreaAtMinimumWindowSize(string? missingFile, string state)
    {
        using var session = new WindowSession();
        session.Window.Width = session.Window.MinWidth;
        session.Window.Height = session.Window.MinHeight;
        Flush();
        if (missingFile is not null)
        {
            session.Window.OpenFiles([Path.Combine(session.Directory, missingFile)]);
            Flush();
            Assert.Empty(session.Engine.OpenedPaths);
            AssertVisibleText(session.Window, $"Could not find \"{missingFile}\".");
        }
        AssertBrandRow(session.Window, shown: true);

        var window = session.Window;
        var video = WindowBounds(Control<Panel>(window, "VideoArea"), window);
        var bands = new[] { "BrandRow", "MessageBar", "TransportBar" }
            .Select(name => Control<Border>(window, name))
            .Where(band => band.IsVisible)
            .Select(band => (band.Name, Bounds: WindowBounds(band, window)))
            .ToArray();
        Assert.Equal(missingFile is not null, bands.Any(band => band.Name == "MessageBar"));
        for (var first = 0; first < bands.Length; first++)
        for (var second = first + 1; second < bands.Length; second++)
        {
            var overlap = bands[first].Bounds.Intersect(bands[second].Bounds);
            Assert.False(overlap.Width > 0.5 && overlap.Height > 0.5,
                $"{bands[first].Name} overlaps {bands[second].Name} ({state}).");
        }
        foreach (var name in new[] { "OpenButton", "DropHint", "ShortcutsButton" })
        {
            var control = Control<Avalonia.Controls.Control>(window, name);
            var shown = control.IsVisible && control.GetVisualAncestors().All(ancestor => ancestor.IsVisible);
            Assert.True(shown || name != "OpenButton", $"OpenButton is hidden ({state}).");
            if (!shown)
                continue;
            var bounds = WindowBounds(control, window);
            Assert.True(bounds.Width > 0 && bounds.Height > 0, $"{name} has no usable bounds ({state}).");
            Assert.True(video.Contains(bounds), $"{name} leaves the video area ({state}).");
            foreach (var band in bands)
            {
                var overlap = bounds.Intersect(band.Bounds);
                Assert.False(overlap.Width > 0.5 && overlap.Height > 0.5, $"{name} overlaps {band.Name} ({state}).");
            }
        }
        SaveScreenshot(window, "minimum-window-" + state);
    }

    [AvaloniaTheory]
    [InlineData(480, 320, false, false)]
    [InlineData(480, 320, false, true)]
    [InlineData(600, 380, false, false)]
    [InlineData(680, 440, false, false)]
    [InlineData(680, 440, false, true)]
    [InlineData(780, 500, false, true)]
    [InlineData(1040, 680, false, false)]
    [InlineData(1040, 680, false, true)]
    [InlineData(1440, 900, false, true)]
    [InlineData(320, 200, true, false)]
    [InlineData(480, 320, true, false)]
    public void PlaybackControlsStayCenteredAndDoNotOverlap(
        int width, int height, bool compact, bool playlist)
    {
        // A recoverable restriction keeps the switch visible even without a native compositor.
        using var session = new WindowSession(new RestrictedBackdropPolicy());
        const string current = "A deliberately long movie title for checking playlist truncation 视频.mp4";
        session.Window.OpenFiles([session.CreateFile(current), session.CreateFile("second.mp4")]);
        session.Engine.Update(session.Engine.Snapshot with { DurationMs = 13_000_000, PositionMs = 3_700_000 });
        Flush();
        if (compact)
            Click(Control<Button>(session.Window, "CompactButton"));
        session.Window.Width = width;
        session.Window.Height = height;
        Flush();
        if (playlist)
            Click(Control<Button>(session.Window, "PlaylistButton"));
        Flush();

        var play = Control<Button>(session.Window, "PlayPauseButton");
        var playBounds = WindowBounds(play, session.Window);
        Assert.InRange(Math.Abs(playBounds.Center.X - session.Window.ClientSize.Width / 2), 0, 1);
        Assert.True(playBounds.Center.Y > session.Window.ClientSize.Height / 2,
            "Playback controls must remain in the bottom part of the window.");

        var visible = AssertControlRowFits(session.Window, $"{width} × {height}");
        Assert.Equal(!compact, visible.Any(item => item.Name == "SettingsButton"));
        foreach (var name in new[] { "PreviousButton", "NextButton" })
        {
            var neighbour = visible.SingleOrDefault(item => item.Name == name);
            if (neighbour.Name is not null)
                Assert.InRange(Math.Abs(neighbour.Bounds.Center.Y - playBounds.Center.Y), 0, 1);
        }
        var seekBounds = visible.Single(item => item.Name == "SeekSlider").Bounds;
        Assert.InRange(Math.Abs(seekBounds.Center.X - playBounds.Center.X), 0, 1);
        var neighbours = visible.Where(item => item.Name is "PreviousButton" or "NextButton").ToArray();
        if (neighbours.Length == 2)
            Assert.InRange(Math.Abs(neighbours.Average(item => item.Bounds.Center.X) - playBounds.Center.X), 0, 1);
        AssertBrandRow(session.Window, shown: !compact, file: current);
        SaveScreenshot(session.Window, $"layout-{width}-{height}-compact-{compact}-playlist-{playlist}");
    }

    [AvaloniaFact]
    public void ClosingTheWindowReleasesTheEngine()
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([session.CreateFile("close.mp4")]);
        Flush();

        session.Window.Close();
        Flush();

        Assert.Equal(1, session.Engine.DisposeCalls);
    }

    private static readonly string[] ControlRow =
    [
        "PreviousButton", "PlayPauseButton", "NextButton", "SettingsButton", "MuteButton", "VolumeSlider",
        "SeekSlider", "SpeedButton", "TracksButton", "PlaylistButton", "CompactButton",
        "FullscreenButton", "TimeText", "DurationText"
    ];

    // Every control the row shows has usable bounds inside the window and overlaps no other.
    private static (string? Name, Rect Bounds)[] AssertControlRowFits(MainWindow window, string state)
    {
        var visible = ControlRow.Select(name => Control<Avalonia.Controls.Control>(window, name))
            .Where(control => control.IsVisible && control.GetVisualAncestors().All(ancestor => ancestor.IsVisible))
            .Select(control => (control.Name, Bounds: WindowBounds(control, window)))
            .ToArray();
        foreach (var item in visible)
        {
            Assert.True(item.Bounds.Width > 0 && item.Bounds.Height > 0, $"{item.Name} has no usable bounds at {state}.");
            Assert.InRange(item.Bounds.Left, -0.5, window.ClientSize.Width - item.Bounds.Width + 0.5);
            Assert.InRange(item.Bounds.Top, -0.5, window.ClientSize.Height - item.Bounds.Height + 0.5);
        }
        for (var first = 0; first < visible.Length; first++)
        for (var second = first + 1; second < visible.Length; second++)
        {
            var overlap = visible[first].Bounds.Intersect(visible[second].Bounds);
            Assert.False(overlap.Width > 0.5 && overlap.Height > 0.5,
                $"{visible[first].Name} overlaps {visible[second].Name} at {state}.");
        }
        return visible;
    }

    // The brand row is the window's first line, the app's icon and name above the video; full screen and the mini
    // player give its height to the video. The icon shares the outer glyph edge of the control bar. `file` is the
    // name of the open file, null while none is open.
    private static void AssertBrandRow(MainWindow window, bool shown, string? file = null)
    {
        // NoPlayer is dark only (App.axaml), so each of its screenshots shows the one theme it has.
        Assert.Equal(Avalonia.Styling.ThemeVariant.Dark, window.ActualThemeVariant);
        var row = Control<Border>(window, "BrandRow");
        var message = Control<Border>(window, "MessageBar");
        // Measured from the window's content, which an app-drawn title bar and frame inset.
        var content = WindowBounds(Control<Grid>(window, "Root"), window);
        Assert.Equal(shown, row.IsVisible);
        var videoTop = WindowBounds(Control<Panel>(window, "VideoArea"), window).Top;
        var expectedTop = message.IsVisible ? WindowBounds(message, window).Bottom
            : shown ? WindowBounds(row, window).Bottom : content.Top;
        Assert.InRange(videoTop, expectedTop - 0.5, expectedTop + 0.5);
        // Window.Title names the file and the app to the system. An app-drawn title bar (Windows 10, software
        // rendering, CLEAR_TEST_APP_FRAME=1) shows the open file's name alone, ending before the window buttons, and
        // nothing while no file is open; the app name is the brand row's.
        Assert.Equal(file is null ? "NoPlayer" : $"{file} - NoPlayer", window.Title);
        var titleBar = window.GetVisualDescendants().OfType<Grid>().FirstOrDefault(grid => grid.Name == "PART_TitleBar");
        if (titleBar is not null && window.WindowState != WindowState.FullScreen)
        {
            Assert.DoesNotContain(titleBar.GetVisualDescendants(), part => part is Image && part.IsEffectivelyVisible);
            Assert.Contains(titleBar.GetVisualDescendants().OfType<Button>(),
                button => AutomationProperties.GetAutomationId(button) == "WindowCloseButton" && button.IsEffectivelyVisible);
            var texts = titleBar.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).ToArray();
            if (file is null)
                Assert.Empty(texts);
            else
            {
                var title = Assert.Single(texts);
                Assert.Equal(file, title.Text);
                var titleBounds = WindowBounds(title, window);
                var buttonsLeft = titleBar.GetVisualDescendants().OfType<Button>()
                    .Where(button => button.IsEffectivelyVisible).Min(button => WindowBounds(button, window).Left);
                Assert.True(titleBounds.Width > 0 && WindowBounds(titleBar, window).Contains(titleBounds),
                    "The file name leaves the title bar.");
                Assert.True(titleBounds.Right <= buttonsLeft + 0.5, "The file name runs into the window buttons.");
            }
        }
        if (!shown)
            return;
        var bounds = WindowBounds(row, window);
        if (titleBar is not null)
            Assert.True(WindowBounds(titleBar, window).Bottom <= bounds.Top + 0.5, "The title bar overlaps the brand row.");
        Assert.InRange(bounds.Top - content.Top, -0.5, 0.5);
        Assert.InRange(bounds.Left - content.Left, -0.5, 0.5);
        Assert.InRange(bounds.Width - content.Width, -0.5, 0.5);
        var logo = Assert.Single(row.GetVisualDescendants().OfType<Image>());
        var name = Assert.Single(row.GetVisualDescendants().OfType<TextBlock>());
        Assert.Equal("NoPlayer", name.Text);
        Assert.True(logo.Source is Bitmap { PixelSize.Width: 22 }, "The brand icon is not its 22 px frame.");
        var logoBounds = WindowBounds(logo, window);
        Assert.True(bounds.Contains(logoBounds) && bounds.Contains(WindowBounds(name, window)),
            "The brand icon or name leaves its row.");
        var glyph = Control<Button>(window, "SettingsButton").GetVisualDescendants()
            .OfType<NoPlayer.App.Controls.Icon>().First();
        Assert.InRange(logoBounds.Left - WindowBounds(glyph, window).Left, -0.5, 0.5);
    }

    private static Flyout OpenSettings(MainWindow window)
    {
        var button = Control<Button>(window, "SettingsButton");
        Click(button);
        var flyout = Assert.IsType<Flyout>(button.Flyout);
        Assert.True(flyout.IsOpen);
        return flyout;
    }

    private static RadioButton[] IconSwatches(MainWindow window) =>
        [Control<RadioButton>(window, "IconSimpleChoice"), Control<RadioButton>(window, "IconDotChoice"),
         Control<RadioButton>(window, "IconPixelChoice")];

    // The window, the taskbar (through the window's icon), the brand row and the chosen swatch follow one choice.
    private static void AssertIconShown(MainWindow window, AppIconStyle style)
    {
        Assert.Same(AppIcons.Assets.GetWindowIcon(style), window.Icon);
        Assert.Same(AppIcons.Assets.GetBitmap(style, 22, window.RenderScaling), Control<Image>(window, "BrandIcon").Source);
        var swatches = IconSwatches(window);
        var chosen = AppIconStyles.All.ToList().IndexOf(style);
        for (var i = 0; i < swatches.Length; i++)
        {
            Assert.Equal(i == chosen, swatches[i].IsChecked == true);
            Assert.Equal(i == chosen, swatches[i].IsTabStop);
        }
    }

    private static T Control<T>(MainWindow window, string name) where T : Avalonia.Controls.Control =>
        window.FindControl<T>(name) ?? throw new Xunit.Sdk.XunitException($"Missing control: {name}");

    private static Rect WindowBounds(Avalonia.Controls.Control control, Window window)
    {
        var origin = control.TranslatePoint(default, window);
        Assert.NotNull(origin);
        return new Rect(origin.Value, control.Bounds.Size);
    }

    private static void Click(Avalonia.Controls.Control control)
    {
        Assert.True(control.IsEnabled);
        var window = TopLevel.GetTopLevel(control);
        Assert.NotNull(window);
        var origin = control.TranslatePoint(default, window);
        Assert.NotNull(origin);
        var point = origin.Value + new Vector(control.Bounds.Width / 2, control.Bounds.Height / 2);
        // Refresh the pointer target when a previous click resized the window.
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Flush();
    }

    private static MenuItem[] VisibleMenuItems(Button button)
    {
        var menu = Assert.IsType<MenuFlyout>(button.Flyout);
        Assert.True(menu.IsOpen);
        var items = menu.Items.OfType<MenuItem>().ToArray();
        Assert.NotEmpty(items);
        foreach (var item in items)
        {
            Assert.NotNull(TopLevel.GetTopLevel(item));
            Assert.True(item.IsVisible && item.GetVisualAncestors().All(ancestor => ancestor.IsVisible));
            Assert.True(item.Bounds.Width > 0 && item.Bounds.Height > 0, $"Menu item '{item.Header}' has no visible bounds.");
            var peer = ControlAutomationPeer.CreatePeerForElement(item);
            Assert.NotNull(peer);
            Assert.Equal(AutomationControlType.MenuItem, peer.GetAutomationControlType());
            Assert.Equal(item.Header?.ToString(), peer.GetName());
        }
        return items;
    }

    private static ToggleState MenuChoiceState(IEnumerable<MenuItem> items, string group, string header)
    {
        var item = Assert.Single(items, item => item.GroupName == group && Equals(item.Header, header));
        return Assert.IsAssignableFrom<IToggleProvider>(ControlAutomationPeer.CreatePeerForElement(item)).ToggleState;
    }

    private static void KeyTap(TopLevel window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Flush();
    }

    private static void AssertVisibleText(Window window, string text) =>
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
            block => block.Text?.Contains(text, StringComparison.Ordinal) == true &&
                     block.IsVisible && block.GetVisualAncestors().All(ancestor => ancestor.IsVisible));

    private static void SaveScreenshot(TopLevel window, string name)
    {
        var directory = Environment.GetEnvironmentVariable("NOPLAYER_TEST_ARTIFACTS") ??
                        Environment.GetEnvironmentVariable("LARRYPLAYER_TEST_ARTIFACTS") ??
                        Path.Combine(AppContext.BaseDirectory, "TestResults", "ui");
        System.IO.Directory.CreateDirectory(directory);
        using var bitmap = window.CaptureRenderedFrame();
        Assert.NotNull(bitmap);
        bitmap.Save(Path.Combine(directory, name + ".png"));
    }

    private static void Flush()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class WindowSession : IDisposable
    {
        public string Directory { get; } = Path.Combine(
            Path.GetTempPath(), "NoPlayer UI " + Guid.NewGuid().ToString("N"));
        public FakePlayerEngine Engine { get; } = new();
        public PlaybackHistory History { get; }
        public MainWindow Window { get; }

        public WindowSession(IBackdropPolicy? backdropPolicy = null, IAppIconSettings? iconSettings = null,
            IBackdropSettings? backdropSettings = null, No.AppUpdates.IAppUpdateService? updates = null,
            AppSettingsFile? playbackSettings = null)
        {
            System.IO.Directory.CreateDirectory(Directory);
            History = new PlaybackHistory(Path.Combine(Directory, "history.json"));
            Window = new MainWindow(Engine, History, backdropSettings, backdropPolicy, iconSettings, updates,
                playbackSettings);
            Window.Show();
            Flush();
        }

        public string CreateFile(string name)
        {
            var path = Path.Combine(Directory, name);
            File.WriteAllText(path, "A fake engine does not decode this file.");
            return path;
        }

        public void Dispose()
        {
            Window.Close();
            Flush();
            System.IO.Directory.Delete(Directory, recursive: true);
        }
    }

    private sealed class RestrictedBackdropPolicy : IBackdropPolicy
    {
        public BackdropAvailability Read(TopLevel topLevel) => BackdropAvailability.HighContrast;
    }

    private sealed class UnsupportedBackdropPolicy : IBackdropPolicy
    {
        public BackdropAvailability Read(TopLevel topLevel) => BackdropAvailability.Unsupported;
    }

    /// <summary>Keeps the icon choice in memory; <see cref="Fail"/> makes saves fail until it is cleared.</summary>
    private sealed class MemoryIconSettings(AppIconStyle saved = AppIconStyle.Simple) : IAppIconSettings
    {
        public AppIconStyle Saved { get; private set; } = saved;
        public List<AppIconStyle> Saves { get; } = [];
        public bool Fail { get; set; }

        public AppIconStyle Load() => Saved;

        public bool Save(AppIconStyle style)
        {
            if (Fail)
                return false;
            Saves.Add(style);
            Saved = style;
            return true;
        }
    }
}
