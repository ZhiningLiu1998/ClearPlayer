using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Clear.Appearance;
using Xunit;

namespace Clear.Appearance.Tests;

public sealed class WindowBackdropTests
{
    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("{\"frostedGlass\":\"false\"}")]
    [InlineData("{\"frostedGlass\":null}")]
    public void InvalidSettingsDoNotPreventStartup(string contents)
    {
        using var directory = new SettingsDirectory();
        File.WriteAllText(directory.Path, contents);

        Assert.Null(new BackdropSettingsFile(directory.Path).Load());
    }

    [Fact]
    public void SettingsPersistBothChoicesAndCanBeReadByANewInstance()
    {
        using var directory = new SettingsDirectory();
        var settings = new BackdropSettingsFile(directory.Path);
        Assert.Null(settings.Load());

        settings.Save(false);
        Assert.False(new BackdropSettingsFile(directory.Path).Load());
        settings.Save(true);
        Assert.True(new BackdropSettingsFile(directory.Path).Load());
    }

    [Fact]
    public void AnUnwritableSettingsPathDoesNotThrow()
    {
        using var directory = new SettingsDirectory();
        Directory.CreateDirectory(directory.Path);
        var settings = new BackdropSettingsFile(directory.Path);

        Assert.Null(settings.Load());
        Assert.Null(Record.Exception(() => settings.Save(false)));
    }

    [AvaloniaFact]
    public void StartupAndSystemChangesDoNotOverwriteTheSavedPreference()
    {
        var settings = new MemorySettings(false);
        var policy = new TestPolicy(BackdropAvailability.HighContrast);
        using var session = new BackdropWindow(settings, policy);

        Assert.False(session.Backdrop.Preferred);
        Assert.Empty(settings.Writes);
        policy.Availability = BackdropAvailability.EnergySaver;
        session.Backdrop.Refresh();
        policy.Availability = BackdropAvailability.Available;
        session.Backdrop.Refresh();

        Assert.False(session.Backdrop.Preferred);
        Assert.Empty(settings.Writes);
        session.Backdrop.Preferred = true;
        session.Backdrop.Preferred = true;
        session.Backdrop.Preferred = false;
        Assert.Equal(new[] { true, false }, settings.Writes);
    }

    [AvaloniaFact]
    public void HeadlessFallbackNeverLeavesATransparentWindow()
    {
        using var session = new BackdropWindow(null, new TestPolicy(BackdropAvailability.Available));

        Assert.True(session.Backdrop.Preferred);
        Assert.Equal(BackdropAvailability.Unsupported, session.Backdrop.Availability);
        AssertOpaque(session);
        session.Backdrop.Preferred = false;
        AssertOpaque(session);
        AssertBlurIsNotRequested(session);
        session.Backdrop.Preferred = true;
        AssertOpaque(session);
    }

    [AvaloniaTheory]
    [InlineData(BackdropAvailability.Unsupported, "Frosted glass")]
    [InlineData(BackdropAvailability.HighContrast, "contrast")]
    [InlineData(BackdropAvailability.TransparencyOff, "transparency")]
    [InlineData(BackdropAvailability.EnergySaver, "energy")]
    [InlineData(BackdropAvailability.RemoteSession, "remote")]
    public void SystemRestrictionsExplainTheDisabledSwitchWithoutLosingPreference(
        BackdropAvailability availability, string reason)
    {
        using var session = new BackdropWindow(new MemorySettings(true), new TestPolicy(availability));

        Assert.True(session.Backdrop.Preferred);
        Assert.Equal(availability, session.Backdrop.Availability);
        Assert.False(session.Switch.IsEnabled);
        Assert.False(session.Switch.IsChecked);
        Assert.Equal(availability != BackdropAvailability.Unsupported, session.Switch.IsVisible);
        Assert.Equal("Frosted glass", AutomationProperties.GetName(session.Switch));
        if (availability == BackdropAvailability.EnergySaver && OperatingSystem.IsMacOS())
            reason = "Power Mode";
        Assert.Contains(reason, ToolTip.GetTip(session.Switch)?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.True(ToolTip.GetShowOnDisabled(session.Switch));
        AssertOpaque(session);
        AssertBlurIsNotRequested(session);
    }

    [AvaloniaFact]
    public void AnUnsupportedRendererAlsoPreservesAnExplicitOffPreference()
    {
        var settings = new MemorySettings(false);
        using var session = new BackdropWindow(settings, new TestPolicy(BackdropAvailability.Unsupported));
        session.Backdrop.Refresh();

        Assert.False(session.Backdrop.Preferred);
        Assert.Empty(settings.Writes);
        Assert.False(session.Switch.IsVisible);
        AssertOpaque(session);
        AssertBlurIsNotRequested(session);
    }

    [AvaloniaFact]
    public void FullscreenAndPolicyRecoveryKeepTheUsersChoice()
    {
        var settings = new MemorySettings(true);
        var policy = new TestPolicy(BackdropAvailability.HighContrast);
        using var session = new BackdropWindow(settings, policy);
        session.Window.WindowState = WindowState.FullScreen;
        Dispatcher.UIThread.RunJobs();
        AssertOpaque(session);
        AssertBlurIsNotRequested(session);
        session.Window.WindowState = WindowState.Normal;
        policy.Availability = BackdropAvailability.Available;
        session.Backdrop.Refresh();

        Assert.True(session.Backdrop.Preferred);
        Assert.Empty(settings.Writes);
        // A real compositor is needed to assert that blur resumes; headless must stay opaque.
        AssertOpaque(session);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpaqueFallbackTracksTheThemeAndDoesNotChangeTheWindowsContent(bool dark)
    {
        using var session = new BackdropWindow(null, new TestPolicy(BackdropAvailability.HighContrast));
        var content = session.Window.Content;
        var color = dark ? Color.Parse("#141416") : Color.Parse("#F5F5F7");
        session.Window.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        session.Window.Resources["BackdropTestSurface"] = new SolidColorBrush(color);
        session.Backdrop.Refresh();
        Dispatcher.UIThread.RunJobs();

        Assert.Same(content, session.Window.Content);
        Assert.Equal(color, Assert.IsAssignableFrom<ISolidColorBrush>(session.Window.Background).Color);
        Assert.Equal(color, Assert.IsAssignableFrom<ISolidColorBrush>(session.Window.TransparencyBackgroundFallback).Color);
        AssertOpaque(session);
    }

    private static void AssertOpaque(BackdropWindow session)
    {
        Dispatcher.UIThread.RunJobs();
        Assert.False(session.Backdrop.IsActive);
        Assert.DoesNotContain(WindowBackdrop.GlassClass, session.Window.Classes);
        Assert.Equal(byte.MaxValue, Assert.IsAssignableFrom<ISolidColorBrush>(session.Window.Background).Color.A);
    }

    private static void AssertBlurIsNotRequested(BackdropWindow session)
    {
        Assert.DoesNotContain(WindowTransparencyLevel.AcrylicBlur, session.Window.TransparencyLevelHint);
        Assert.DoesNotContain(WindowTransparencyLevel.Blur, session.Window.TransparencyLevelHint);
    }

    private sealed class MemorySettings(bool? value) : IBackdropSettings
    {
        public List<bool> Writes { get; } = [];
        public bool? Load() => value;
        public void Save(bool frostedGlass) => Writes.Add(frostedGlass);
    }

    private sealed class TestPolicy(BackdropAvailability availability) : IBackdropPolicy
    {
        public BackdropAvailability Availability { get; set; } = availability;
        public BackdropAvailability Read(TopLevel topLevel) => Availability;
    }

    private sealed class BackdropWindow : IDisposable
    {
        public Window Window { get; } = new() { Width = 320, Height = 240 };
        public ToggleButton Switch { get; } = new();
        public WindowBackdrop Backdrop { get; }

        public BackdropWindow(IBackdropSettings? settings, IBackdropPolicy policy)
        {
            Window.Resources["BackdropTestSurface"] = new SolidColorBrush(Color.Parse("#141416"));
            Window.Content = Switch;
            Backdrop = WindowBackdrop.Attach(Window, "BackdropTestSurface", settings, policy);
            Backdrop.BindSwitch(Switch);
            Window.Show();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose() => Window.Close();
    }

    private sealed class SettingsDirectory : IDisposable
    {
        private readonly string _directory = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "ClearBackdrop.Tests", Guid.NewGuid().ToString("N"));

        public string Path => System.IO.Path.Combine(_directory, "settings.json");

        public SettingsDirectory() => Directory.CreateDirectory(_directory);
        public void Dispose() => Directory.Delete(_directory, true);
    }
}
