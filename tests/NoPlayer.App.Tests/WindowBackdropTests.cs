using System.Reflection;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using No.Appearance;
using Xunit;

namespace No.Appearance.Tests;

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegacySettingsAreReadWithoutCreatingANewFile(bool preferred)
    {
        using var current = new SettingsDirectory();
        using var legacy = new SettingsDirectory();
        new BackdropSettingsFile(legacy.Path).Save(preferred);
        var original = File.ReadAllBytes(legacy.Path);

        Assert.Equal(preferred, new BackdropSettingsFile(current.Path, legacy.Path).Load());
        Assert.False(File.Exists(current.Path));
        Assert.Equal(original, File.ReadAllBytes(legacy.Path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CurrentSettingsTakePrecedenceOverLegacySettings(bool preferred)
    {
        using var current = new SettingsDirectory();
        using var legacy = new SettingsDirectory();
        new BackdropSettingsFile(current.Path).Save(preferred);
        new BackdropSettingsFile(legacy.Path).Save(!preferred);

        Assert.Equal(preferred, new BackdropSettingsFile(current.Path, legacy.Path).Load());
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("{}")]
    public void InvalidCurrentSettingsDoNotRestoreTheLegacyPreference(string contents)
    {
        using var current = new SettingsDirectory();
        using var legacy = new SettingsDirectory();
        File.WriteAllText(current.Path, contents);
        new BackdropSettingsFile(legacy.Path).Save(false);

        Assert.Null(new BackdropSettingsFile(current.Path, legacy.Path).Load());
        Assert.Equal(contents, File.ReadAllText(current.Path));
    }

    [Fact]
    public void ChangingALegacyPreferenceWritesOnlyTheNewFile()
    {
        using var current = new SettingsDirectory();
        using var legacy = new SettingsDirectory();
        new BackdropSettingsFile(legacy.Path).Save(false);
        var original = File.ReadAllBytes(legacy.Path);
        var settings = new BackdropSettingsFile(current.Path, legacy.Path);
        Assert.False(settings.Load());

        settings.Save(true);

        Assert.True(new BackdropSettingsFile(current.Path, legacy.Path).Load());
        Assert.Equal(original, File.ReadAllBytes(legacy.Path));
    }

    [Fact]
    public void InvalidLegacySettingsDoNotPreventSavingTheNewPreference()
    {
        using var current = new SettingsDirectory();
        using var legacy = new SettingsDirectory();
        File.WriteAllText(legacy.Path, "broken json");
        var settings = new BackdropSettingsFile(current.Path, legacy.Path);
        Assert.Null(settings.Load());
        Assert.False(File.Exists(current.Path));

        settings.Save(false);

        Assert.False(new BackdropSettingsFile(current.Path, legacy.Path).Load());
        Assert.Equal("broken json", File.ReadAllText(legacy.Path));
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

    [Fact]
    public void EarlierNamesAreReadNewestFirstAndOnlyUntilOneExists()
    {
        using var current = new SettingsDirectory();
        using var previous = new SettingsDirectory();
        using var oldest = new SettingsDirectory();
        new BackdropSettingsFile(oldest.Path).Save(true);

        Assert.True(new BackdropSettingsFile(current.Path, previous.Path, oldest.Path).Load());

        new BackdropSettingsFile(previous.Path).Save(false);
        Assert.False(new BackdropSettingsFile(current.Path, previous.Path, oldest.Path).Load());

        File.WriteAllText(previous.Path, "{");
        Assert.Null(new BackdropSettingsFile(current.Path, previous.Path, oldest.Path).Load());
        Assert.False(File.Exists(current.Path));
        Assert.Equal("{", File.ReadAllText(previous.Path));
    }

    [Fact]
    public void TheIconStyleAndTheFrostedGlassChoiceKeepEachOther()
    {
        using var directory = new SettingsDirectory();
        var file = new AppSettingsFile(directory.Path);
        var backdrop = new BackdropSettingsFile(file);
        var icon = new AppIconSettingsFile(file);

        backdrop.Save(false);
        Assert.True(icon.Save(AppIconStyle.Dot));
        backdrop.Save(true);

        var reopened = new AppSettingsFile(directory.Path);
        Assert.True(new BackdropSettingsFile(reopened).Load());
        Assert.Equal(AppIconStyle.Dot, new AppIconSettingsFile(reopened).Load());
        Assert.True(icon.Save(AppIconStyle.Pixel));
        Assert.True(new BackdropSettingsFile(reopened).Load());
        Assert.Equal(AppIconStyle.Pixel, new AppIconSettingsFile(reopened).Load());
    }

    [Theory]
    [InlineData(AppIconStyle.Simple, "simple")]
    [InlineData(AppIconStyle.Dot, "dot")]
    [InlineData(AppIconStyle.Pixel, "pixel")]
    public void EachIconStyleIsSavedByNameAndReadByANewInstance(AppIconStyle style, string saved)
    {
        using var directory = new SettingsDirectory();

        Assert.True(new AppIconSettingsFile(new AppSettingsFile(directory.Path)).Save(style));

        Assert.Equal(style, new AppIconSettingsFile(new AppSettingsFile(directory.Path)).Load());
        using var document = JsonDocument.Parse(File.ReadAllBytes(directory.Path));
        Assert.Equal(saved, document.RootElement.GetProperty("iconStyle").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"iconStyle\":\"\"}")]
    [InlineData("{\"iconStyle\":\"Dot\"}")]
    [InlineData("{\"iconStyle\":\"negative\"}")]
    [InlineData("{\"iconStyle\":2}")]
    [InlineData("{\"iconStyle\":null,\"frostedGlass\":false}")]
    public void AMissingOrUnknownIconStyleIsSimpleAndTheFileStaysAsItWas(string contents)
    {
        using var directory = new SettingsDirectory();
        File.WriteAllText(directory.Path, contents);

        Assert.Equal(AppIconStyle.Simple, new AppIconSettingsFile(new AppSettingsFile(directory.Path)).Load());
        Assert.Equal(contents, File.ReadAllText(directory.Path));
    }

    [Fact]
    public void TheFirstWriteCarriesAnEarlierFileOverAndLeavesItUnchanged()
    {
        using var current = new SettingsDirectory();
        using var previous = new SettingsDirectory();
        File.WriteAllText(previous.Path, "{\"frostedGlass\":false,\"other\":[1,2]}");
        var original = File.ReadAllBytes(previous.Path);
        var file = new AppSettingsFile(current.Path, previous.Path);

        Assert.True(new AppIconSettingsFile(file).Save(AppIconStyle.Dot));

        Assert.False(new BackdropSettingsFile(current.Path).Load());
        Assert.Equal(AppIconStyle.Dot, new AppIconSettingsFile(new AppSettingsFile(current.Path)).Load());
        using var document = JsonDocument.Parse(File.ReadAllBytes(current.Path));
        Assert.Equal(2, document.RootElement.GetProperty("other").GetArrayLength());
        Assert.Equal(original, File.ReadAllBytes(previous.Path));
    }

    [Fact]
    public void AnUnreadableFileIsReplacedOnlyByTheKeyBeingSaved()
    {
        using var current = new SettingsDirectory();
        using var previous = new SettingsDirectory();
        File.WriteAllText(current.Path, "not json");
        new BackdropSettingsFile(previous.Path).Save(false);

        Assert.True(new AppIconSettingsFile(new AppSettingsFile(current.Path, previous.Path)).Save(AppIconStyle.Pixel));

        Assert.Null(new BackdropSettingsFile(current.Path, previous.Path).Load());
        Assert.Equal(AppIconStyle.Pixel, new AppIconSettingsFile(new AppSettingsFile(current.Path, previous.Path)).Load());
    }

    [Fact]
    public void AFailedIconSaveIsReported()
    {
        using var directory = new SettingsDirectory();
        Directory.CreateDirectory(directory.Path);
        var icon = new AppIconSettingsFile(new AppSettingsFile(directory.Path));

        Assert.False(icon.Save(AppIconStyle.Dot));
        Assert.Equal(AppIconStyle.Simple, icon.Load());
        Assert.False(File.Exists(directory.Path + ".tmp"));
    }

    [Fact]
    public void IconStylesHaveStableKeysNamesAndOrder()
    {
        Assert.Equal(new[] { AppIconStyle.Simple, AppIconStyle.Dot, AppIconStyle.Pixel }, AppIconStyles.All);
        foreach (var style in AppIconStyles.All)
            Assert.Equal(style, AppIconStyles.Parse(AppIconStyles.Key(style)));
        Assert.Equal(new[] { "Simple", "Dot", "Pixel" }, AppIconStyles.All.Select(AppIconStyles.Name));
        Assert.Equal(AppIconStyle.Simple, AppIconStyles.Parse(null));
        Assert.Equal(new Uri("avares://NoApp/Assets/AppIcons/noapp-pixel.ico"),
            new AppIconAssets("NoApp", "noapp").GetUri(AppIconStyle.Pixel));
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

    [AvaloniaFact]
    public void HidingTheWindowStopsTheEffectAndShowingItKeepsThePreference()
    {
        var settings = new MemorySettings(true);
        using var session = new BackdropWindow(settings, new TestPolicy(BackdropAvailability.Available));
        Assert.Contains(WindowTransparencyLevel.AcrylicBlur, session.Window.TransparencyLevelHint);

        session.Window.Hide();
        Dispatcher.UIThread.RunJobs();

        AssertBlurIsNotRequested(session);
        AssertOpaque(session);
        Assert.True(session.Backdrop.Preferred);
        Assert.Empty(settings.Writes);

        session.Window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(WindowTransparencyLevel.AcrylicBlur, session.Window.TransparencyLevelHint);
        Assert.True(session.Backdrop.Preferred);
        Assert.Empty(settings.Writes);
    }

    [AvaloniaFact]
    public void MinimizingAndRestoringKeepTheRequestedMaterialAndPreference()
    {
        var settings = new MemorySettings(true);
        using var session = new BackdropWindow(settings, new TestPolicy(BackdropAvailability.Available));
        ReportNativeBlur(session);
        var hint = session.Window.TransparencyLevelHint;
        var hintChanges = 0;
        session.Window.PropertyChanged += (_, args) =>
        {
            if (args.Property == TopLevel.TransparencyLevelHintProperty)
                hintChanges++;
        };

        session.Window.WindowState = WindowState.Minimized;
        Dispatcher.UIThread.RunJobs();

        Assert.True(session.Backdrop.IsActive);
        Assert.Same(hint, session.Window.TransparencyLevelHint);
        Assert.True(session.Backdrop.Preferred);
        Assert.Empty(settings.Writes);

        session.Window.WindowState = WindowState.Normal;
        Dispatcher.UIThread.RunJobs();
        Assert.True(session.Backdrop.IsActive);
        Assert.Same(hint, session.Window.TransparencyLevelHint);
        Assert.Contains(WindowTransparencyLevel.AcrylicBlur, session.Window.TransparencyLevelHint);
        Assert.Equal(0, hintChanges);
        Assert.True(session.Backdrop.Preferred);
        Assert.Empty(settings.Writes);
    }

    [AvaloniaTheory]
    [InlineData(BackdropAvailability.HighContrast)]
    [InlineData(BackdropAvailability.Available)]
    public void UnchangedRefreshDoesNotNotifyOrWriteSettings(BackdropAvailability availability)
    {
        var settings = new MemorySettings(true);
        using var session = new BackdropWindow(settings, new TestPolicy(availability));
        var notifications = 0;
        session.Backdrop.Changed += (_, _) => notifications++;

        for (var i = 0; i < 10; i++)
            session.Backdrop.Refresh();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0, notifications);
        Assert.Empty(settings.Writes);
        Assert.True(session.Backdrop.Preferred);
    }

    [AvaloniaFact]
    public void ClosingTheWindowStopsTheEffectAndFurtherSystemReads()
    {
        var policy = new TestPolicy(BackdropAvailability.Available);
        using var session = new BackdropWindow(null, policy);
        ReportNativeBlur(session);
        Assert.True(session.Backdrop.IsActive);
        session.Window.Close();
        Dispatcher.UIThread.RunJobs();
        var reads = policy.ReadCount;
        var notifications = 0;
        session.Backdrop.Changed += (_, _) => notifications++;

        session.Backdrop.Refresh();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(reads, policy.ReadCount);
        Assert.Equal(0, notifications);
        AssertBlurIsNotRequested(session);
        Assert.False(session.Backdrop.IsActive);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASuspendedActiveEffectRestoresOpaqueSurfacesAndCanResume(bool hide)
    {
        var settings = new MemorySettings(true);
        using var session = new BackdropWindow(settings, new TestPolicy(BackdropAvailability.Available));
        ReportNativeBlur(session);
        Assert.True(session.Backdrop.IsActive);
        Assert.Contains(WindowBackdrop.GlassClass, session.Window.Classes);
        Assert.Equal(0, Assert.IsAssignableFrom<ISolidColorBrush>(session.Window.Background).Color.A);

        if (hide)
            session.Window.Hide();
        else
            session.Window.WindowState = WindowState.FullScreen;
        AssertOpaque(session);
        AssertBlurIsNotRequested(session);

        if (hide)
            session.Window.Show();
        else
            session.Window.WindowState = WindowState.Normal;
        Dispatcher.UIThread.RunJobs();
        ReportNativeBlur(session);

        Assert.True(session.Backdrop.IsActive);
        Assert.True(session.Backdrop.Preferred);
        Assert.Empty(settings.Writes);
    }

    [AvaloniaFact]
    public void ASystemRestrictionRemovesAnActiveEffectAndRecoveryRespectsTheSavedChoice()
    {
        var settings = new MemorySettings(true);
        var policy = new TestPolicy(BackdropAvailability.Available);
        using var session = new BackdropWindow(settings, policy);
        ReportNativeBlur(session);
        Assert.True(session.Backdrop.IsActive);

        policy.Availability = BackdropAvailability.EnergySaver;
        session.Backdrop.Refresh();
        AssertOpaque(session);
        AssertBlurIsNotRequested(session);
        Assert.False(session.Switch.IsEnabled);
        Assert.True(session.Reason.IsVisible);

        policy.Availability = BackdropAvailability.Available;
        session.Backdrop.Refresh();
        ReportNativeBlur(session);
        Assert.True(session.Backdrop.IsActive);
        Assert.True(session.Switch.IsEnabled);
        Assert.True(session.Switch.IsChecked);
        Assert.False(session.Reason.IsVisible);
        Assert.Null(AutomationProperties.GetHelpText(session.Switch));
        Assert.Empty(settings.Writes);
    }

    [AvaloniaFact]
    public void ASynchronousNativeResponseDoesNotNotifyTheSameStateTwice()
    {
        using var session = new BackdropWindow(new MemorySettings(false),
            new TestPolicy(BackdropAvailability.Available));
        var states = new List<(BackdropAvailability, bool, bool)>();
        session.Backdrop.Changed += (_, _) =>
            states.Add((session.Backdrop.Availability, session.Backdrop.Preferred, session.Backdrop.IsActive));
        session.Window.PropertyChanged += (_, args) =>
        {
            if (args.Property == TopLevel.TransparencyLevelHintProperty
                && session.Window.TransparencyLevelHint.Contains(WindowTransparencyLevel.AcrylicBlur))
                ReportNativeBlur(session);
        };

        session.Backdrop.Preferred = true;

        Assert.True(session.Backdrop.IsActive);
        Assert.Single(states);
        Assert.Equal((BackdropAvailability.Available, true, true), states[0]);
    }

    private static void ReportNativeBlur(BackdropWindow session)
    {
        // Exercise the controller's native-level callback; headless does not render a real backdrop.
        // Avalonia 11.3.23 keeps that platform callback internal, so invoke its TopLevel handler.
        var callback = typeof(TopLevel).GetMethod("HandleTransparencyLevelChanged",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(callback);
        callback.Invoke(session.Window, [WindowTransparencyLevel.AcrylicBlur]);
        Dispatcher.UIThread.RunJobs();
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
        // The reason is read where the switch is: on screen while it can come back, and for assistive technology.
        Assert.Contains(reason, AutomationProperties.GetHelpText(session.Switch) ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.Equal(availability != BackdropAvailability.Unsupported, session.Reason.IsVisible);
        if (availability != BackdropAvailability.Unsupported)
            Assert.Contains(reason, session.Reason.Text ?? "", StringComparison.OrdinalIgnoreCase);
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
        Assert.False(session.Reason.IsVisible);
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
        public int ReadCount { get; private set; }
        public BackdropAvailability Read(TopLevel topLevel)
        {
            ReadCount++;
            return Availability;
        }
    }

    private sealed class BackdropWindow : IDisposable
    {
        public Window Window { get; } = new() { Width = 320, Height = 240 };
        public ToggleButton Switch { get; } = new();
        public TextBlock Reason { get; } = new();
        public WindowBackdrop Backdrop { get; }

        public BackdropWindow(IBackdropSettings? settings, IBackdropPolicy policy)
        {
            Window.Resources["BackdropTestSurface"] = new SolidColorBrush(Color.Parse("#141416"));
            Window.Content = new StackPanel { Children = { Switch, Reason } };
            Backdrop = WindowBackdrop.Attach(Window, "BackdropTestSurface", settings, policy);
            Backdrop.BindSwitch(Switch, Reason);
            Window.Show();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose() => Window.Close();
    }

    private sealed class SettingsDirectory : IDisposable
    {
        private readonly string _directory = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "NoBackdrop.Tests", Guid.NewGuid().ToString("N"));

        public string Path => System.IO.Path.Combine(_directory, "settings.json");

        public SettingsDirectory() => Directory.CreateDirectory(_directory);
        public void Dispose() => Directory.Delete(_directory, true);
    }
}
