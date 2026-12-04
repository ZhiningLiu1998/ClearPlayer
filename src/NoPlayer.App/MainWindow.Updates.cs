using Avalonia.Input;
using Avalonia.Interactivity;
using No.AppUpdates;

namespace NoPlayer.App;

public partial class MainWindow
{
    private UpdatesEntry? _updatesEntry;

    // The injectable constructor calls this with its argument, null unless a test passes a service; the production
    // constructor then calls it once more with the real one. Without a service the Updates row stays hidden. Nothing
    // here checks for updates: only the user's click does, and only Restart to update closes the player.
    partial void InitializeUpdates(IAppUpdateService? updates)
    {
        if (_updatesEntry is not null)
            return;
        UpdatesButton.IsVisible = updates is not null;
        if (updates is null)
            return;
        _updatesEntry = new UpdatesEntry(this, updates, "NoPlayer", UpdatesButton, UpdatesStatus, UpdatesBadge,
            SettingsButton, SettingsBadge)
        {
            AppIcon = scaling => AppIcons.Assets.GetBitmap(IconStyle, UpdatesWindow.AppIconSize, scaling),
            PrepareWindow = DarkTitleBar.Apply
        };
        UpdatesButton.Click += OnUpdatesClick;
    }

    // Settings has already closed its flyout. Playback goes on while the window is open, which has a focus ring when
    // the row was reached by keyboard.
    private async void OnUpdatesClick(object? sender, RoutedEventArgs e)
    {
        if (_dialogOpen || _updatesEntry is null)
            return;
        var keyboard = _keyboardInput;
        _dialogOpen = true;
        try
        {
            await _updatesEntry.ShowAsync(keyboard);
        }
        finally
        {
            _dialogOpen = false;
        }
        // Settings closed before the window opened, so focus returns to its button; after a restart the window is gone.
        if (IsVisible)
            SettingsButton.Focus(keyboard ? NavigationMethod.Tab : NavigationMethod.Unspecified);
    }
}
