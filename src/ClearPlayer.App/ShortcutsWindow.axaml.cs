using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ClearPlayer.App;

public sealed record Shortcut(string Action, params string[] Keys);

public sealed record ShortcutGroup(string Title, params Shortcut[] Items);

public partial class ShortcutsWindow : Window
{
    internal static readonly ShortcutGroup[] Left =
    [
        new("Playback",
            new Shortcut("Play or pause", "Space"),
            new Shortcut("Back or forward 5 seconds", "Left", "Right"),
            new Shortcut("Back or forward 30 seconds", "Ctrl+Left", "Ctrl+Right"),
            new Shortcut("Slower or faster", "[", "]"),
            new Shortcut("Normal speed", "="),
            new Shortcut("Previous or next file", "P", "N", "PgUp", "PgDn")),
        new("Audio and subtitles",
            new Shortcut("Volume up or down", "Up", "Down"),
            new Shortcut("Mute", "M"),
            new Shortcut("Next audio track", "B"),
            new Shortcut("Next subtitle track", "V"))
    ];

    internal static readonly ShortcutGroup[] Right =
    [
        new("View",
            new Shortcut("Full screen", "F", "F11", "Alt+Enter"),
            new Shortcut("Exit full screen", "Esc"),
            new Shortcut("Mini player, always on top", "T"),
            new Shortcut("Playlist", "L"),
            new Shortcut("Frosted glass", "G")),
        new("File",
            new Shortcut("Open files", "Ctrl+O"),
            new Shortcut("Keyboard shortcuts", "F1"))
    ];

    public ShortcutsWindow()
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
        LeftGroups.ItemsSource = Left;
        RightGroups.ItemsSource = Right;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
