using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using No.Appearance;
using No.AppUpdates;
using No.AppUpdates.Tests;
using Xunit;

namespace NoPlayer.App.Tests;

public sealed partial class MainWindowTests
{
    [AvaloniaTheory]
    [InlineData(480, 320, false)]
    [InlineData(480, 320, true)]
    [InlineData(1040, 680, true)]
    public void GlassStylesKeepUpdatesAndExpandedSettingsInsideTheWindow(int width, int height, bool liquid)
    {
        var directory = System.IO.Directory.CreateTempSubdirectory("NoPlayer-glass-layout-");
        try
        {
            var settings = new BackdropSettingsFile(Path.Combine(directory.FullName, "settings.json"));
            var updates = new UpdatesWindowTests.FakeUpdates(new UpdateSnapshot
            {
                Phase = UpdatePhase.Current, CurrentVersion = "0.2.0", CanCheck = true
            });
            using var session = new WindowSession(backdropSettings: settings, updates: updates);
            var window = session.Window;
            window.Width = width;
            window.Height = height;
            window.OpenFiles([session.CreateFile("A short film.mp4"), session.CreateFile("Another film.mp4")]);
            Flush();
            OpenSettings(window);
            if (liquid)
                Click(Control<RadioButton>(window, "GlassLiquidChoice"));
            Click(Control<ToggleButton>(window, "AdvancedButton"));
            Assert.Equal(liquid, window.Classes.Contains(WindowBackdrop.LiquidClass));
            Assert.Equal(liquid ? GlassStyle.Liquid : null, settings.LoadStyle());
            Assert.False(window.Backdrop.IsActive); // This renderer has no system backdrop.
            var surface = TopLevel.GetTopLevel(Control<RadioButton>(window, "GlassLiquidChoice"));
            Assert.NotNull(surface);
            foreach (var name in new[]
                     { "GlassFrostedChoice", "GlassLiquidChoice", "GlassStrengthSlider", "UpdatesButton",
                         "AdvancedButton", "IconSimpleChoice", "IconDotChoice", "IconPixelChoice" })
            {
                var control = Control<Control>(window, name);
                Assert.True(control.IsEffectivelyVisible, name);
                var position = control.TranslatePoint(default, surface);
                Assert.NotNull(position);
                Assert.True(new Rect(surface.ClientSize).Inflate(0.5).Contains(
                    new Rect(position.Value, control.Bounds.Size)), $"{name} leaves the settings surface.");
            }
            SaveScreenshot(surface, $"settings-{(liquid ? "liquid" : "frosted")}-{width}-{height}");
            Assert.IsType<Flyout>(Control<Button>(window, "SettingsButton").Flyout).Hide();
            Flush();
            SaveScreenshot(window, $"panes-{(liquid ? "liquid" : "frosted")}-{width}-{height}");
        }
        finally { directory.Delete(recursive: true); }
    }
}
