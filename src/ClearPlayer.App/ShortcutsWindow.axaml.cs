using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ClearPlayer.App;

public sealed record Shortcut(string Action, string Keys);

public partial class ShortcutsWindow : Window
{
    internal static readonly Shortcut[] All =
    [
        new("Play or pause", "Space"),
        new("Back or forward 5 seconds", "← / →"),
        new("Back or forward 30 seconds", "Ctrl+← / Ctrl+→"),
        new("Volume up or down", "↑ / ↓"),
        new("Mute", "M"),
        new("Slower or faster", "[ / ]"),
        new("Normal speed", "="),
        new("Previous or next file", "P / N, PgUp / PgDn"),
        new("Next audio track", "B"),
        new("Next subtitle track", "V"),
        new("Full screen", "F, F11, Alt+Enter"),
        new("Exit full screen", "Esc"),
        new("Mini player, always on top", "T"),
        new("Playlist", "L"),
        new("Open files", "Ctrl+O"),
        new("Keyboard shortcuts", "F1")
    ];

    public ShortcutsWindow()
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
        ShortcutList.ItemsSource = All;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
