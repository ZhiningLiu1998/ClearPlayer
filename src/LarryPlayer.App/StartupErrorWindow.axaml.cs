using Avalonia.Controls;
using Avalonia.Interactivity;
using Larry.Appearance;

namespace LarryPlayer.App;

/// <summary>Shown instead of the player when its playback engine cannot start.</summary>
public partial class StartupErrorWindow : Window
{
    private readonly string _details;

    public StartupErrorWindow() : this(string.Empty) { }

    /// <param name="details">The technical error; it is not shown, only copied when the user asks.</param>
    public StartupErrorWindow(string details)
    {
        _details = details;
        InitializeComponent();
        DarkTitleBar.Apply(this);
        WindowCorners.Attach(this);
    }

    private async void OnCopyDetailsClick(object? sender, RoutedEventArgs e) =>
        CopyDetailsButton.Content = await TryCopyDetailsAsync() ? "Copied" : "Couldn't copy";

    private async Task<bool> TryCopyDetailsAsync()
    {
        if (Clipboard is not { } clipboard)
            return false;
        try
        {
            await clipboard.SetTextAsync(_details);
            return true;
        }
        catch (Exception)
        {
            // Another app can hold the clipboard; the button says so and the user can try again.
            return false;
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
