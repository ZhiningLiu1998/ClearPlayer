using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using No.Appearance;
using Xunit;

namespace No.Appearance.Tests;

public sealed class GlassSettingsTests
{
    [AvaloniaTheory]
    [InlineData(null, null, 100)]
    [InlineData(true, null, 100)]
    [InlineData(false, null, 0)]
    [InlineData(false, 60, 60)]
    [InlineData(true, 0, 0)]
    [InlineData(true, 42, 42)]
    public void DefaultStrengthDoesNotReplaceAnExistingChoice(bool? old, int? strength, int expected)
    {
        var settings = new Settings { Legacy = old, SavedIntensity = strength };
        using var window = new GlassWindow(settings);
        Assert.Equal(expected, window.Backdrop.Intensity);
        Assert.Equal(expected > 0, window.Backdrop.Preferred);
        Assert.Equal(GlassStyle.Frosted, window.Backdrop.Style);
        Assert.Empty(settings.IntensityWrites);
        Assert.Empty(settings.StyleWrites);
        window.Policy.Availability = BackdropAvailability.EnergySaver;
        window.Backdrop.Refresh();
        Assert.Equal(expected, window.Backdrop.Intensity);
        Assert.Empty(settings.IntensityWrites);
    }

    [Theory]
    [InlineData("{\"glassIntensity\":-1,\"glassStyle\":\"unknown\"}")]
    [InlineData("{\"glassIntensity\":101,\"glassStyle\":3}")]
    [InlineData("{\"glassIntensity\":50.5,\"glassStyle\":null}")]
    [InlineData("{\"glassIntensity\":\"60\",\"glassStyle\":\"Liquid\"}")]
    [InlineData("{\"glassIntensity\":null}")]
    [InlineData("{")]
    public void InvalidGlassValuesDoNotChangeTheSettingsDocument(string content)
    {
        using var files = new Files();
        File.WriteAllText(files.Current, content);
        var settings = new BackdropSettingsFile(files.Current);
        Assert.Null(settings.LoadIntensity());
        Assert.Null(settings.LoadStyle());
        Assert.Equal(content, File.ReadAllText(files.Current));
    }

    [Fact]
    public void TheFirstGlassSaveMigratesTheOldDocumentWithoutLosingOtherSettings()
    {
        using var files = new Files();
        const string original = "{\"frostedGlass\":false,\"iconStyle\":\"pixel\",\"other\":{\"value\":7}}";
        File.WriteAllText(files.Legacy, original);
        var settings = new BackdropSettingsFile(files.Current, files.Legacy);
        Assert.False(settings.Load());
        Assert.False(File.Exists(files.Current));
        Assert.True(settings.SaveIntensity(35));
        Assert.True(settings.SaveStyle(GlassStyle.Liquid));
        var reopened = new BackdropSettingsFile(files.Current, files.Legacy);
        Assert.Equal(35, reopened.LoadIntensity());
        Assert.Equal(GlassStyle.Liquid, reopened.LoadStyle());
        using var json = JsonDocument.Parse(File.ReadAllBytes(files.Current));
        Assert.Equal("pixel", json.RootElement.GetProperty("iconStyle").GetString());
        Assert.Equal(7, json.RootElement.GetProperty("other").GetProperty("value").GetInt32());
        Assert.Equal(original, File.ReadAllText(files.Legacy));
    }

    [AvaloniaFact]
    public void PreviewingASliderDoesNotSaveEveryFrameAndACommitSurvivesReopening()
    {
        var settings = new Settings { SavedIntensity = 60 };
        using (var window = new GlassWindow(settings))
        {
            window.Backdrop.SetIntensity(20, save: false);
            window.Backdrop.SetIntensity(35, save: false);
            Assert.Equal(35, window.Backdrop.Intensity);
            Assert.Equal(60, settings.SavedIntensity);
            Assert.Empty(settings.IntensityWrites);
            window.Backdrop.SetIntensity(35);
            Assert.Equal(new[] { 35 }, settings.IntensityWrites);
        }
        using var reopened = new GlassWindow(settings);
        Assert.Equal(35, reopened.Backdrop.Intensity);
    }

    [AvaloniaFact]
    public void AFailedSaveRestoresTheCommittedStrengthAndTheNextSuccessClearsTheError()
    {
        var settings = new Settings { SavedIntensity = 60, FailIntensity = true };
        using var window = new GlassWindow(settings);
        window.Backdrop.SetIntensity(90, save: false);
        window.Backdrop.SetIntensity(90);
        Assert.Equal(60, window.Backdrop.Intensity);
        Assert.Equal(60, settings.SavedIntensity);
        Assert.True(window.Backdrop.SaveFailed);
        settings.FailIntensity = false;
        window.Backdrop.SetIntensity(80);
        Assert.Equal(80, window.Backdrop.Intensity);
        Assert.Equal(80, settings.SavedIntensity);
        Assert.False(window.Backdrop.SaveFailed);
    }

    [AvaloniaFact]
    public void SwitchingTheEffectOffAndOnRestoresTheLastNonzeroStrength()
    {
        var settings = new Settings { SavedIntensity = 35 };
        using var window = new GlassWindow(settings);
        window.Backdrop.Preferred = false;
        Assert.Equal(0, window.Backdrop.Intensity);
        window.Backdrop.Preferred = true;
        Assert.Equal(35, window.Backdrop.Intensity);
        Assert.Equal(new[] { 0, 35 }, settings.IntensityWrites);
    }

    [AvaloniaTheory]
    [InlineData(BackdropAvailability.HighContrast)]
    [InlineData(BackdropAvailability.Unsupported)]
    public void LiquidStyleCanBeSelectedWhileThePlatformKeepsTheWindowOpaque(BackdropAvailability availability)
    {
        var settings = new Settings();
        using var window = new GlassWindow(settings);
        window.Policy.Availability = availability;
        window.Backdrop.Refresh();
        window.Backdrop.Style = GlassStyle.Liquid;
        Assert.Contains(WindowBackdrop.LiquidClass, window.Window.Classes);
        Assert.DoesNotContain(WindowBackdrop.GlassClass, window.Window.Classes);
        Assert.False(window.Backdrop.IsActive);
        Assert.Equal(255, Assert.IsAssignableFrom<ISolidColorBrush>(window.Window.Background).Color.A);
        Assert.Equal(new[] { GlassStyle.Liquid }, settings.StyleWrites);
        Assert.Empty(settings.IntensityWrites);
    }

    [AvaloniaFact]
    public void StyleSaveFailureDoesNotLeaveTheNewStyleApplied()
    {
        var settings = new Settings { SavedStyle = GlassStyle.Frosted, FailStyle = true };
        using var window = new GlassWindow(settings);
        window.Backdrop.Style = GlassStyle.Liquid;
        Assert.Equal(GlassStyle.Frosted, window.Backdrop.Style);
        Assert.DoesNotContain(WindowBackdrop.LiquidClass, window.Window.Classes);
        Assert.True(window.Backdrop.SaveFailed);
        settings.FailStyle = false;
        window.Backdrop.Style = GlassStyle.Liquid;
        Assert.Equal(GlassStyle.Liquid, window.Backdrop.Style);
        Assert.False(window.Backdrop.SaveFailed);
    }

    [AvaloniaTheory]
    [InlineData(BackdropAvailability.HighContrast)]
    [InlineData(BackdropAvailability.Unsupported)]
    public void GlassControlsExplainTheRestrictionAndKeepStyleAvailable(BackdropAvailability availability)
    {
        using var window = new GlassWindow(new Settings());
        window.Policy.Availability = availability;
        window.Backdrop.Refresh();
        var frosted = new RadioButton();
        var liquid = new RadioButton();
        var strength = new Slider { Minimum = 0, Maximum = 100 };
        var reading = new TextBlock();
        var reason = new TextBlock();
        var error = new TextBlock();
        window.Backdrop.BindControls(frosted, liquid, strength, reading, reason, error);
        Assert.False(strength.IsEnabled);
        Assert.True(frosted.IsEnabled);
        Assert.True(liquid.IsEnabled);
        Assert.True(frosted.IsVisible);
        Assert.True(liquid.IsVisible);
        Assert.True(strength.IsVisible);
        Assert.True(reason.IsVisible);
        Assert.False(string.IsNullOrWhiteSpace(reason.Text));
        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(strength)));
        Assert.Equal(100, strength.Value);
        Assert.True(frosted.IsChecked);
        Assert.False(error.IsVisible);
    }

    private sealed class GlassWindow : IDisposable
    {
        public Window Window { get; } = new() { Width = 400, Height = 300 };
        public Policy Policy { get; } = new();
        public WindowBackdrop Backdrop { get; }
        public GlassWindow(IBackdropSettings settings)
        {
            Window.Resources["Surface"] = new SolidColorBrush(Color.Parse("#202020"));
            Backdrop = WindowBackdrop.Attach(Window, "Surface", settings, Policy);
            Window.Show();
            Dispatcher.UIThread.RunJobs();
        }
        public void Dispose() { Window.Close(); Dispatcher.UIThread.RunJobs(); }
    }

    private sealed class Policy : IBackdropPolicy
    {
        public BackdropAvailability Availability { get; set; } = BackdropAvailability.HighContrast;
        public BackdropAvailability Read(TopLevel topLevel) => Availability;
    }

    private sealed class Settings : IGlassSettings
    {
        public bool? Legacy;
        public int? SavedIntensity;
        public GlassStyle? SavedStyle;
        public bool FailIntensity, FailStyle;
        public List<int> IntensityWrites { get; } = [];
        public List<GlassStyle> StyleWrites { get; } = [];
        public bool? Load() => Legacy;
        public void Save(bool value) => Legacy = value;
        public int? LoadIntensity() => SavedIntensity;
        public GlassStyle? LoadStyle() => SavedStyle;
        public bool SaveIntensity(int value)
        {
            IntensityWrites.Add(value);
            if (FailIntensity) return false;
            SavedIntensity = value;
            return true;
        }
        public bool SaveStyle(GlassStyle value)
        {
            StyleWrites.Add(value);
            if (FailStyle) return false;
            SavedStyle = value;
            return true;
        }
    }

    private sealed class Files : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "no-glass-tests-" + Guid.NewGuid().ToString("N"));
        public string Current => Path.Combine(root, "settings.json");
        public string Legacy => Path.Combine(root, "legacy.json");
        public Files() => Directory.CreateDirectory(root);
        public void Dispose() => Directory.Delete(root, recursive: true);
    }
}
