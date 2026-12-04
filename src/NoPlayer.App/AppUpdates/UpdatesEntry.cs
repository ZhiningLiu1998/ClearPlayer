using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace No.AppUpdates;

/// <summary>
/// Keeps the Updates row in Settings, its dot and the dot on the Settings button in step with the service, and opens
/// the Updates window. The dots show while an update is in play (found, downloading, ready, or a retry is waiting), so
/// they stay after the window closes. The entry owns the service and disposes it when the owner window closes.
/// The same file is in NoPlayer and NoZip.
/// </summary>
public sealed class UpdatesEntry : IDisposable
{
    private readonly Window _owner;
    private readonly IAppUpdateService _updates;
    private readonly string _appName;
    private readonly Button _row;
    private readonly TextBlock _status;
    private readonly Control _rowBadge;
    private readonly Control _settingsButton;
    private readonly Control _settingsBadge;
    private readonly string _rowName;
    private readonly string _settingsName;
    private UpdatesWindow? _window;
    private string? _restartBlockedReason;
    private int _refreshQueued;
    private bool _disposed;

    /// <param name="row">The Updates row; <paramref name="status"/> is its caption and <paramref name="rowBadge"/> its dot.</param>
    /// <param name="settingsButton">The Settings button, whose accessible name carries a pending update.</param>
    public UpdatesEntry(Window owner, IAppUpdateService updates, string appName, Button row, TextBlock status,
        Control rowBadge, Control settingsButton, Control settingsBadge)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _updates = updates ?? throw new ArgumentNullException(nameof(updates));
        _appName = appName ?? throw new ArgumentNullException(nameof(appName));
        _row = row ?? throw new ArgumentNullException(nameof(row));
        _status = status ?? throw new ArgumentNullException(nameof(status));
        _rowBadge = rowBadge ?? throw new ArgumentNullException(nameof(rowBadge));
        _settingsButton = settingsButton ?? throw new ArgumentNullException(nameof(settingsButton));
        _settingsBadge = settingsBadge ?? throw new ArgumentNullException(nameof(settingsBadge));
        _rowName = AutomationProperties.GetName(row) is { Length: > 0 } rowName ? rowName : "Updates";
        _settingsName = AutomationProperties.GetName(settingsButton) is { Length: > 0 } name ? name : "Settings";
        row.IsVisible = true;
        updates.StateChanged += OnStateChanged;
        updates.RestartRequested += OnRestartRequested;
        owner.Closed += OnOwnerClosed;
        Refresh();
    }

    /// <summary>The icon the window shows beside the app's name, read each time it opens.</summary>
    public Func<IImage?>? AppIcon { get; init; }

    /// <summary>App-specific setup before the window is shown, such as its title bar theme.</summary>
    public Action<Window>? PrepareWindow { get; init; }

    /// <summary>
    /// While set, Restart to update stays disabled and the window says why; the app sets it while work that a
    /// restart would interrupt is running, and clears it when that work ends.
    /// </summary>
    public string? RestartBlockedReason
    {
        get => _restartBlockedReason;
        set
        {
            _restartBlockedReason = value;
            if (_window is not null)
                _window.RestartBlockedReason = value;
        }
    }

    public bool IsOpen => _window is not null;

    /// <summary>Shows the Updates window over the owner until it closes; one at a time.</summary>
    /// <param name="keyboard">True when the user opened it from the keyboard, which shows the focus ring.</param>
    public async Task ShowAsync(bool keyboard = false)
    {
        if (_disposed || _window is not null)
            return;
        var window = new UpdatesWindow(_updates, _appName, AppIcon?.Invoke())
        {
            Icon = _owner.Icon,
            FocusVisible = keyboard,
            RestartBlockedReason = _restartBlockedReason
        };
        PrepareWindow?.Invoke(window);
        _window = window;
        try
        {
            await window.ShowDialog(_owner);
        }
        finally
        {
            _window = null;
        }
    }

    /// <summary>The row's caption: the version until a check, then its result or what the update is doing.</summary>
    public static string Caption(UpdateSnapshot state) => state.Phase switch
    {
        UpdatePhase.Checking => "Checking…",
        UpdatePhase.Current => "Up to date",
        UpdatePhase.Available => state.LatestVersion is { Length: > 0 } version ? version + " available" : "Update available",
        UpdatePhase.Downloading => state.ProgressPercent is { } percent ? $"Downloading {percent}%" : "Downloading…",
        UpdatePhase.Ready => "Ready to install",
        UpdatePhase.Installing => "Restarting…",
        UpdatePhase.Failed => "Update failed",
        _ => state.CurrentVersion
    };

    /// <summary>A newer version is in play: found, downloading, ready, or waiting for a retry.</summary>
    public static bool IsPending(UpdateSnapshot state) => state.Phase switch
    {
        UpdatePhase.Available or UpdatePhase.Downloading or UpdatePhase.Ready or UpdatePhase.Installing => true,
        UpdatePhase.Failed => state.CanDownload || state.CanInstall,
        _ => false
    };

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _updates.StateChanged -= OnStateChanged;
        _updates.RestartRequested -= OnRestartRequested;
        _owner.Closed -= OnOwnerClosed;
        _updates.Dispose();
    }

    // Events can come from a worker thread. One redraw is queued at a time, and it reads the latest state.
    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) != 0)
            return;
        Dispatcher.UIThread.Post(() =>
        {
            Volatile.Write(ref _refreshQueued, 0);
            Refresh();
        });
    }

    // Raised only after the user chose Restart to update and the installer is ready. The owner closes as usual, so
    // whatever it saves on closing, such as playback positions, is kept.
    private void OnRestartRequested(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        if (_disposed)
            return;
        _window?.Close();
        _owner.Close();
    });

    private void OnOwnerClosed(object? sender, EventArgs e) => Dispose();

    private void Refresh()
    {
        if (_disposed)
            return;
        var state = _updates.State;
        var caption = Caption(state);
        var pending = IsPending(state);
        _status.Text = caption;
        _rowBadge.IsVisible = pending;
        _settingsBadge.IsVisible = pending;
        AutomationProperties.SetName(_row, string.IsNullOrEmpty(caption) ? _rowName : $"{_rowName}, {caption}");
        AutomationProperties.SetName(_settingsButton, pending ? $"{_settingsName}, {caption}" : _settingsName);
    }
}
