using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using No.Appearance;
using No.AppUpdates;
using No.AppUpdates.Tests;
using NoPlayer.Core;
using Xunit;

namespace NoPlayer.App.Tests;

public sealed partial class MainWindowTests
{
    [AvaloniaFact]
    public void ClosingSettingsCommitsThePendingStrengthBeforeTheDebounce()
    {
        var directory = System.IO.Directory.CreateTempSubdirectory("NoPlayer-glass-save-");
        try
        {
            var settings = new BackdropSettingsFile(Path.Combine(directory.FullName, "settings.json"));
            using var session = new WindowSession(backdropSettings: settings);
            var flyout = OpenSettings(session.Window);
            // Deliver the value-change event directly; the headless host has no native backdrop.
            Control<Slider>(session.Window, "GlassStrengthSlider").Value = 42;
            Assert.Null(settings.LoadIntensity());
            flyout.Hide();
            Flush();
            Assert.Equal(42, settings.LoadIntensity());
        }
        finally { directory.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public void RepeatOneRestartsAtEndButManualNextStillChangesFiles()
    {
        using var session = new WindowSession();
        var first = session.CreateFile("first.mp4");
        var second = session.CreateFile("second.mp4");
        session.Window.OpenFiles([first, second]);
        KeyTap(session.Window, PhysicalKey.R);
        KeyTap(session.Window, PhysicalKey.R);
        Assert.Equal("Repeat one", AutomationProperties.GetName(Control<ToggleButton>(session.Window, "RepeatButton")));
        var opened = session.Engine.OpenedPaths.Count;
        session.Engine.Update(session.Engine.Snapshot with { IsPlaying = false, PositionMs = 120_000 });
        Flush();
        Assert.True(session.Engine.OpenedPaths.Count > opened);
        Assert.Equal(first, session.Engine.Snapshot.Path);
        KeyTap(session.Window, PhysicalKey.N);
        Assert.Equal(second, session.Engine.Snapshot.Path);
        KeyTap(session.Window, PhysicalKey.S);
        Assert.True(Control<ToggleButton>(session.Window, "ShuffleButton").IsChecked);
        KeyTap(session.Window, PhysicalKey.S);
        Assert.False(Control<ToggleButton>(session.Window, "ShuffleButton").IsChecked);
    }

    [AvaloniaFact]
    public void DelayKeysChangeTheIntendedTrackAndRespectTheRange()
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([session.CreateFile("timing.mp4")]);
        KeyTap(session.Window, PhysicalKey.X);
        Assert.Equal(50, session.Engine.Snapshot.SubtitleDelayMs);
        Assert.Equal(0, session.Engine.Snapshot.AudioDelayMs);
        KeyTap(session.Window, PhysicalKey.Z, RawInputModifiers.Shift);
        Assert.Equal(-50, session.Engine.Snapshot.AudioDelayMs);
        KeyTap(session.Window, PhysicalKey.Z);
        Assert.Equal(0, session.Engine.Snapshot.SubtitleDelayMs);
        session.Engine.Update(session.Engine.Snapshot with { AudioDelayMs = 60_000 });
        Flush();
        KeyTap(session.Window, PhysicalKey.X, RawInputModifiers.Shift);
        Assert.Equal(60_000, session.Engine.Snapshot.AudioDelayMs);
        session.Window.OpenFiles([session.CreateFile("next.mp4")]);
        Assert.Equal(0, session.Engine.Snapshot.AudioDelayMs);
        Assert.Equal(0, session.Engine.Snapshot.SubtitleDelayMs);
    }

    [AvaloniaFact]
    public void ChapterChoicesSeekAndDisappearWhenTheNextFileHasNone()
    {
        using var session = new WindowSession();
        session.Window.OpenFiles([session.CreateFile("chapters.mp4")]);
        session.Engine.Update(session.Engine.Snapshot with
        {
            Chapters = [new(0, "Opening", 0, 8_000), new(1, "Second", 8_000, 112_000)],
            ChapterIndex = 0
        });
        Flush();
        var button = Control<Button>(session.Window, "TracksButton");
        Click(button);
        var menu = Assert.IsType<MenuFlyout>(button.Flyout);
        var chapters = Assert.Single(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, "Chapters"));
        var choices = chapters.Items.OfType<MenuItem>().ToArray();
        Assert.True(choices[0].IsChecked);
        choices[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Flush();
        Assert.Equal(8_000, session.Engine.SeekPositions[^1]);
        menu.Hide();
        session.Window.OpenFiles([session.CreateFile("no-chapters.mp4")]);
        Click(button);
        menu = Assert.IsType<MenuFlyout>(button.Flyout);
        Assert.DoesNotContain(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, "Chapters"));
        menu.Hide();
    }

    [AvaloniaFact]
    public void PlaybackChoicesLoadWithoutWritingAndClosingFlushesOnlyChangedValues()
    {
        var directory = System.IO.Directory.CreateTempSubdirectory("NoPlayer-preferences-");
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            const string before = "{\"volume\":37,\"muted\":true,\"repeat\":\"one\",\"shuffle\":true,\"iconStyle\":\"pixel\",\"unknown\":7}";
            File.WriteAllText(path, before);
            var settings = new AppSettingsFile(path);
            using (var session = new WindowSession(playbackSettings: settings))
            {
                Assert.Equal(37, session.Engine.Snapshot.Volume);
                Assert.True(session.Engine.Snapshot.IsMuted);
                Assert.Equal("Repeat one", AutomationProperties.GetName(Control<ToggleButton>(session.Window, "RepeatButton")));
                Assert.True(Control<ToggleButton>(session.Window, "ShuffleButton").IsChecked);
                Assert.Equal(before, File.ReadAllText(path));
                session.Window.OpenFiles([session.CreateFile("preferences.mp4")]);
                KeyTap(session.Window, PhysicalKey.M);
                KeyTap(session.Window, PhysicalKey.ArrowUp);
                KeyTap(session.Window, PhysicalKey.R);
                KeyTap(session.Window, PhysicalKey.S);
            }
            using var saved = JsonDocument.Parse(File.ReadAllBytes(path));
            Assert.Equal(42, saved.RootElement.GetProperty("volume").GetInt32());
            Assert.False(saved.RootElement.GetProperty("muted").GetBoolean());
            Assert.Equal("off", saved.RootElement.GetProperty("repeat").GetString());
            Assert.False(saved.RootElement.GetProperty("shuffle").GetBoolean());
            Assert.Equal("pixel", saved.RootElement.GetProperty("iconStyle").GetString());
            Assert.Equal(7, saved.RootElement.GetProperty("unknown").GetInt32());
            using var reopened = new WindowSession(playbackSettings: new AppSettingsFile(path));
            Assert.Equal(42, reopened.Engine.Snapshot.Volume);
            Assert.False(reopened.Engine.Snapshot.IsMuted);
        }
        finally { directory.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public void UpdatesLeavePlaybackRunningAndSaveItsPositionOnlyWhenRestartIsRequested()
    {
        var service = new UpdatesWindowTests.FakeUpdates(new UpdateSnapshot
        {
            CurrentVersion = "0.2.0", LatestVersion = "0.3.0", Phase = UpdatePhase.Ready, CanInstall = true
        });
        using var session = new WindowSession(updates: service);
        var path = session.CreateFile("update.mp4");
        session.Window.OpenFiles([path]);
        session.Engine.Seek(42_000);
        Flush();
        Assert.Empty(service.Calls);
        OpenSettings(session.Window);
        Click(Control<Button>(session.Window, "UpdatesButton"));
        var dialog = Assert.Single(session.Window.OwnedWindows.OfType<UpdatesWindow>());
        Assert.True(session.Engine.Snapshot.IsPlaying);
        KeyTap(dialog, PhysicalKey.Escape);
        Assert.True(session.Window.IsVisible);
        Assert.False(service.Disposed);
        Assert.Empty(service.Calls);
        Assert.True(Control<Avalonia.Controls.Shapes.Ellipse>(session.Window, "SettingsBadge").IsVisible);
        service.RequestRestart();
        Flush();
        Assert.False(session.Window.IsVisible);
        Assert.True(service.Disposed);
        Assert.Equal(42_000, session.History.GetResumePosition(path));
    }
}
