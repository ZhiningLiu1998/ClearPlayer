using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace ClearPlayer.App.Tests;

public sealed class StartupErrorWindowTests
{
    private const string Details = "DllNotFoundException: missing-library.dll\nTechnical details for diagnostics only.";

    [AvaloniaFact]
    public void StartupErrorExplainsRecoveryWithoutShowingTechnicalPaths()
    {
        var window = Open();
        try
        {
            var message = Control<TextBlock>(window, "StartupErrorMessage");
            Assert.Contains("extract the whole zip", message.Text);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text?.Contains("missing-library.dll", StringComparison.Ordinal) == true);
            Assert.False(window.CanResize);
            Assert.False(window.CanMinimize);
            Assert.InRange(window.Bounds.Width, 400, 480);
            Assert.InRange(window.Bounds.Height, 120, 300);
            Assert.True(Control<Button>(window, "StartupCloseButton").IsDefault);
            Assert.True(Control<Button>(window, "StartupCloseButton").IsCancel);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task CopyDetailsCopiesTheOriginalErrorOnlyAfterTheUserRequestsIt()
    {
        var window = Open();
        try
        {
            Assert.NotNull(window.Clipboard);
            await window.Clipboard.SetTextAsync("Unchanged clipboard");
            Assert.Equal("Unchanged clipboard", await window.Clipboard.TryGetTextAsync());
            var copy = Control<Button>(window, "CopyDetailsButton");
            copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Flush();

            Assert.Equal(Details, await window.Clipboard.TryGetTextAsync());
            Assert.Equal("Copied", copy.Content);
            Assert.True(window.IsVisible);
        }
        finally
        {
            if (window.Clipboard is { } clipboard)
                await clipboard.ClearAsync();
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Escape)]
    public void KeyboardCanCloseTheStartupError(PhysicalKey key)
    {
        var window = Open();
        try
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            if (window.IsVisible)
                window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Flush();
            Assert.False(window.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CloseButtonClosesTheStartupError()
    {
        var window = Open();
        try
        {
            Control<Button>(window, "StartupCloseButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Flush();
            Assert.False(window.IsVisible);
        }
        finally { window.Close(); }
    }

    private static StartupErrorWindow Open()
    {
        var window = new StartupErrorWindow(Details);
        window.Show();
        Flush();
        return window;
    }

    private static T Control<T>(Window window, string id) where T : Control =>
        Assert.Single(window.GetVisualDescendants().OfType<T>(),
            control => AutomationProperties.GetAutomationId(control) == id);

    private static void Flush()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }
}
