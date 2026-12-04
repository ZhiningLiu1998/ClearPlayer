using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using No.Appearance;

namespace No.AppUpdates;

/// <summary>
/// The app's version and its update: check, download, then restart to install. The service does the work and keeps
/// it going while this window is closed; closing the window never cancels anything, only Cancel does. Restart to
/// update is the only action that ends the app. The same file is in NoPlayer and NoZip.
/// </summary>
public partial class UpdatesWindow : Window
{
    private readonly IAppUpdateService? _updates;
    private readonly Func<double, IImage?>? _appIcon;
    private Step _step;
    private string? _restartBlockedReason;
    private string? _actionError;
    private int _refreshQueued;
    private bool _closed;

    public UpdatesWindow() : this(null, string.Empty, null) { }

    /// <summary>The width the app's icon is drawn at, for the frame the app passes in.</summary>
    public const double AppIconSize = 40;

    /// <param name="appIcon">The app's icon for a scaling, drawn at <see cref="AppIconSize"/>; null leaves it out.</param>
    public UpdatesWindow(IAppUpdateService? updates, string appName, Func<double, IImage?>? appIcon)
    {
        _updates = updates;
        _appIcon = appIcon;
        InitializeComponent();
        WindowCorners.Attach(this);
        AppNameText.Text = appName;
        ShowAppIcon();
        // On a screen with another scaling the icon takes the frame for it.
        ScalingChanged += (_, _) => ShowAppIcon();
        if (updates is not null)
            updates.StateChanged += OnStateChanged;
        Refresh();
    }

    private void ShowAppIcon()
    {
        AppIconImage.Source = _appIcon?.Invoke(RenderScaling);
        AppIconImage.IsVisible = AppIconImage.Source is not null;
    }

    /// <summary>While set, Restart to update stays disabled and one line under the status says why.</summary>
    public string? RestartBlockedReason
    {
        get => _restartBlockedReason;
        set
        {
            if (_restartBlockedReason == value)
                return;
            _restartBlockedReason = value;
            Refresh();
        }
    }

    /// <summary>Shows the focus ring on the first button, for a window opened from the keyboard.</summary>
    public bool FocusVisible { get; init; }

    // Focus goes to Check for updates, Download or Try again, which a stray key can only start. Restart to update
    // ends the app, so it waits for a click or for Tab, never for a Space meant for the player.
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (StepButton.IsVisible && StepButton.IsEffectivelyEnabled)
            StepButton.Focus(FocusVisible ? NavigationMethod.Tab : NavigationMethod.Unspecified);
    }

    // Esc closes the window only; a check or a download carries on.
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            Close();
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        if (_updates is not null)
            _updates.StateChanged -= OnStateChanged;
        base.OnClosed(e);
    }

    // Events can come from a worker thread. One redraw is queued at a time, and it reads the latest state.
    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) != 0)
            return;
        Dispatcher.UIThread.Post(() =>
        {
            Volatile.Write(ref _refreshQueued, 0);
            if (_closed)
                return;
            // A new state supersedes the error the last click hit.
            _actionError = null;
            Refresh();
        });
    }

    private async void OnStepClick(object? sender, RoutedEventArgs e)
    {
        if (_updates is not { } updates)
            return;
        await Run(_step switch
        {
            Step.Download => () => updates.DownloadAsync(),
            _ => () => updates.CheckAsync()
        });
    }

    private async void OnRestartClick(object? sender, RoutedEventArgs e)
    {
        if (_updates is { } updates && _restartBlockedReason is null)
            await Run(() => updates.InstallAsync());
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => _updates?.Cancel();

    // The service reports every outcome through its state. This only catches a call that could not start or a task
    // that failed, so the window never reads as working when nothing happened.
    private async Task Run(Func<Task> action)
    {
        _actionError = null;
        try
        {
            await action();
        }
        catch (Exception error)
        {
            _actionError = error.Message;
        }
        if (!_closed)
            Refresh();
    }

    private void Refresh()
    {
        if (_updates?.State is not { } state)
        {
            VersionText.Text = null;
            StatusRow.IsVisible = ProgressRow.IsVisible = ReasonText.IsVisible = false;
            CancelButton.IsVisible = StepButton.IsVisible = RestartButton.IsVisible = false;
            return;
        }
        VersionText.Text = "Version " + state.CurrentVersion;

        var message = _actionError ?? state.Message;
        StatusText.Text = message;
        StatusRow.IsVisible = !string.IsNullOrWhiteSpace(message);
        ErrorGlyph.IsVisible = _actionError is not null || state.Phase == UpdatePhase.Failed;

        var downloading = state.Phase == UpdatePhase.Downloading;
        ProgressRow.IsVisible = downloading;
        // Until the size is known the bar sweeps; then it fills and the percentage shows.
        DownloadProgress.IsIndeterminate = downloading && state.ProgressPercent is null;
        DownloadProgress.Value = state.ProgressPercent ?? 0;
        PercentText.Text = downloading && state.ProgressPercent is { } percent ? percent + "%" : null;

        CancelButton.IsVisible = state.Phase is UpdatePhase.Checking or UpdatePhase.Downloading;

        var restart = state.Phase is UpdatePhase.Ready or UpdatePhase.Installing ||
                      (state.Phase == UpdatePhase.Failed && state.CanInstall);
        var blocked = restart && _restartBlockedReason is not null;
        RestartButton.IsVisible = restart;
        RestartButton.IsEnabled = state.CanInstall && !blocked;
        ReasonText.Text = blocked ? _restartBlockedReason : null;
        ReasonText.IsVisible = blocked;

        // Restart to update takes the step button's place; focus does not pass to it by itself.
        if (restart && StepButton.IsFocused)
            FocusManager?.ClearFocus();
        StepButton.IsVisible = !restart;
        if (restart)
            return;
        var (step, label, primary, enabled) = NextStep(state);
        _step = step;
        StepButton.Content = label;
        StepButton.Classes.Set("primary", primary);
        StepButton.Classes.Set("push", !primary);
        StepButton.IsEnabled = enabled;
    }

    // Download is the primary action once a newer version is known; checking is not.
    private static (Step Step, string Label, bool Primary, bool Enabled) NextStep(UpdateSnapshot state) => state.Phase switch
    {
        UpdatePhase.Available or UpdatePhase.Downloading => (Step.Download, "Download", true, state.CanDownload),
        UpdatePhase.Failed when state.CanDownload => (Step.Download, "Try again", true, true),
        UpdatePhase.Failed => (Step.Check, "Try again", false, state.CanCheck),
        _ => (Step.Check, "Check for updates", false, state.CanCheck)
    };

    private enum Step
    {
        Check,
        Download
    }
}
