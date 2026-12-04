using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using No.Appearance;
using No.Appearance.Tests;
using Xunit;

namespace No.AppUpdates.Tests;

public sealed class UpdatesWindowTests
{
    [AvaloniaTheory]
    [InlineData(UpdatePhase.Idle, "Check for updates", "check")]
    [InlineData(UpdatePhase.Available, "Download", "download")]
    [InlineData(UpdatePhase.Failed, "Try again", "check")]
    public void TheActionMatchesTheCurrentUpdateStep(UpdatePhase phase, string label, string operation)
    {
        var service = new FakeUpdates(Snapshot(phase));
        using var view = new View(service);
        var step = Control<Button>(view.Window, "StepButton");
        Assert.Equal(label, step.Content);
        Click(step);
        Assert.Equal(new[] { operation }, service.Calls);
        Assert.True(view.Window.IsVisible);
        Assert.DoesNotContain("restart", service.Calls);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFailedDownloadOrInstallRetriesTheOperationThatStillHasItsData(bool prepared)
    {
        var service = new FakeUpdates(Snapshot(UpdatePhase.Failed) with
        {
            CanDownload = !prepared, CanInstall = prepared
        });
        using var view = new View(service);
        var button = Control<Button>(view.Window, prepared ? "RestartButton" : "StepButton");
        Assert.Equal(prepared ? "Restart to update" : "Try again", button.Content);
        Assert.True(Control<Avalonia.Controls.Shapes.Path>(view.Window, "ErrorGlyph").IsVisible);
        Click(button);
        Assert.Equal(new[] { prepared ? "restart" : "download" }, service.Calls);
    }

    [AvaloniaFact]
    public void ReadinessNeverStartsAnInstallOrFocusesRestartByItself()
    {
        var service = new FakeUpdates(Snapshot(UpdatePhase.Available));
        using var view = new View(service);
        service.Publish(Snapshot(UpdatePhase.Ready));
        Flush();
        var restart = Control<Button>(view.Window, "RestartButton");
        Assert.True(restart.IsVisible);
        Assert.True(restart.IsEnabled);
        Assert.False(restart.IsFocused);
        Assert.Empty(service.Calls);
        view.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        view.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Flush();
        Assert.Empty(service.Calls);
        Click(restart);
        Assert.Equal(new[] { "restart" }, service.Calls);
    }

    [AvaloniaFact]
    public void BusyArchiveWorkBlocksRestartUntilItFinishes()
    {
        var service = new FakeUpdates(Snapshot(UpdatePhase.Ready));
        using var view = new View(service);
        view.Window.RestartBlockedReason = "Finish creating the archive before restarting.";
        var restart = Control<Button>(view.Window, "RestartButton");
        Assert.False(restart.IsEnabled);
        Assert.Contains("creating", Control<TextBlock>(view.Window, "ReasonText").Text);
        Click(restart);
        Assert.Empty(service.Calls);
        view.Window.RestartBlockedReason = null;
        Assert.True(restart.IsEnabled);
        Click(restart);
        Assert.Equal(new[] { "restart" }, service.Calls);
    }

    [AvaloniaFact]
    public async Task ProgressFromAWorkerUpdatesTheViewAndClosingItDoesNotCancelTheDownload()
    {
        var service = new FakeUpdates(Snapshot(UpdatePhase.Downloading));
        using var view = new View(service);
        var bar = Control<ProgressBar>(view.Window, "DownloadProgress");
        Assert.True(bar.IsIndeterminate);
        await Task.Run(() => service.Publish(Snapshot(UpdatePhase.Downloading) with { ProgressPercent = 47 }));
        Flush();
        Assert.False(bar.IsIndeterminate);
        Assert.Equal(47, bar.Value);
        Assert.Equal("47%", Control<TextBlock>(view.Window, "PercentText").Text);
        Assert.Equal("Download progress", AutomationProperties.GetName(bar));
        view.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Flush();
        Assert.False(view.Window.IsVisible);
        Assert.Empty(service.Calls);
        Assert.False(service.Disposed);
    }

    [AvaloniaTheory]
    [InlineData(UpdatePhase.Checking)]
    [InlineData(UpdatePhase.Downloading)]
    public void OnlyTheExplicitCancelActionCancelsWork(UpdatePhase phase)
    {
        var service = new FakeUpdates(Snapshot(phase));
        using var view = new View(service);
        var cancel = Control<Button>(view.Window, "CancelButton");
        Assert.True(cancel.IsVisible);
        Assert.False(Control<Button>(view.Window, "StepButton").IsEnabled);
        Click(cancel);
        Assert.Equal(new[] { "cancel" }, service.Calls);
        Assert.True(view.Window.IsVisible);
    }

    [AvaloniaFact]
    public void AnUnavailableBuildShowsItsReasonAndDoesNotCheck()
    {
        var service = new FakeUpdates(Snapshot(UpdatePhase.Idle) with
        {
            CanCheck = false, Message = "Run the complete portable app package to use in-app updates."
        });
        using var view = new View(service);
        Assert.False(Control<Button>(view.Window, "StepButton").IsEnabled);
        Assert.Contains("portable", Control<TextBlock>(view.Window, "StatusText").Text);
        Assert.Equal("Version 0.2.0", Control<TextBlock>(view.Window, "VersionText").Text);
        Assert.Empty(service.Calls);
    }

    [AvaloniaFact]
    public async Task TheEntryKeepsItsBadgeAndClosesTheOwnerOnlyAfterRestartIsRequested()
    {
        var service = new FakeUpdates(Snapshot(UpdatePhase.Available));
        var owner = new Window { Width = 640, Height = 480 };
        var row = new Button();
        var status = new TextBlock();
        var rowBadge = new Border();
        var settings = new Button();
        var settingsBadge = new Border();
        owner.Show();
        using var entry = new UpdatesEntry(owner, service, "No app", row, status, rowBadge, settings, settingsBadge);
        try
        {
            Assert.True(settingsBadge.IsVisible);
            Assert.Contains("available", AutomationProperties.GetName(settings));
            var dialog = entry.ShowAsync();
            Flush();
            Assert.True(entry.IsOpen);
            Assert.True(owner.IsVisible);
            service.Publish(Snapshot(UpdatePhase.Ready));
            Flush();
            Assert.True(owner.IsVisible);
            Assert.False(service.Disposed);
            service.RequestRestart();
            Flush();
            await dialog;
            Assert.False(owner.IsVisible);
            Assert.False(entry.IsOpen);
            Assert.True(service.Disposed);
        }
        finally { owner.Close(); Flush(); }
    }

    private static UpdateSnapshot Snapshot(UpdatePhase phase) => new()
    {
        CurrentVersion = "0.2.0", LatestVersion = "0.3.0", Phase = phase,
        Message = phase == UpdatePhase.Failed ? "Couldn't check for updates. Try again." : "Update state.",
        CanCheck = phase is UpdatePhase.Idle or UpdatePhase.Current or UpdatePhase.Available or UpdatePhase.Failed,
        CanDownload = phase == UpdatePhase.Available,
        CanInstall = phase == UpdatePhase.Ready
    };

    private static T Control<T>(Window window, string name) where T : Control =>
        window.FindControl<T>(name) ?? throw new InvalidOperationException("Missing " + name);

    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Flush();
    }

    // The app's icon shows its frame for 40 px at the window's own scaling, and again on a screen with another one.
    [AvaloniaFact]
    public void TheAppIconTakesTheFrameForEachScaling()
    {
        var app = typeof(UpdatesWindow).Assembly.GetName().Name!;
        var assets = new AppIconAssets(app, app.ToLowerInvariant());
        var window = new UpdatesWindow(null, "No app",
            scaling => assets.GetBitmap(AppIconStyle.Simple, UpdatesWindow.AppIconSize, scaling));
        window.Show();
        Flush();
        try
        {
            var image = window.FindControl<Image>("AppIconImage")!;
            Assert.True(image.IsVisible);
            Assert.Equal(new PixelSize(40, 40), Assert.IsAssignableFrom<Bitmap>(image.Source).PixelSize);
            ScreenScaling.Set(window, 1.5);
            Flush();
            Assert.Equal(new PixelSize(64, 64), Assert.IsAssignableFrom<Bitmap>(image.Source).PixelSize);
        }
        finally
        {
            window.Close();
            Flush();
        }
    }

    private static void Flush() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }

    private sealed class View : IDisposable
    {
        public UpdatesWindow Window { get; }
        public View(IAppUpdateService service)
        {
            Window = new UpdatesWindow(service, "No app", null);
            Window.Show();
            Flush();
        }
        public void Dispose() { Window.Close(); Flush(); }
    }

    internal sealed class FakeUpdates(UpdateSnapshot state) : IAppUpdateService
    {
        public UpdateSnapshot State { get; private set; } = state;
        public List<string> Calls { get; } = [];
        public bool Disposed { get; private set; }
        public event EventHandler? StateChanged;
        public event EventHandler? RestartRequested;
        public void Publish(UpdateSnapshot value) { State = value; StateChanged?.Invoke(this, EventArgs.Empty); }
        public void RequestRestart() => RestartRequested?.Invoke(this, EventArgs.Empty);
        public Task CheckAsync(CancellationToken token = default) { Calls.Add("check"); return Task.CompletedTask; }
        public Task DownloadAsync(CancellationToken token = default) { Calls.Add("download"); return Task.CompletedTask; }
        public Task InstallAsync(CancellationToken token = default) { Calls.Add("restart"); return Task.CompletedTask; }
        public void Cancel() => Calls.Add("cancel");
        public void Dispose() => Disposed = true;
    }
}
