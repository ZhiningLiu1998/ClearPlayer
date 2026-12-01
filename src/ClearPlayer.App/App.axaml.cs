using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using Clear.Appearance;

namespace ClearPlayer.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        WindowCorners.Register();
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = CreateMainWindow(desktop.Args ?? []);
        base.OnFrameworkInitializationCompleted();
    }

    private static Window CreateMainWindow(string[] files)
    {
        MainWindow window;
        try
        {
            window = new MainWindow();
        }
        catch (Exception error)
        {
            // Usually the bundled VLC libraries are missing or cannot be loaded.
            return new Window
            {
                Title = "ClearPlayer",
                Width = 520,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Content = new SelectableTextBlock
                {
                    Margin = new Thickness(24),
                    TextWrapping = TextWrapping.Wrap,
                    Text = "ClearPlayer could not start its playback engine.\n\n" + error.Message
                }
            };
        }

        if (files.Length > 0)
            window.Opened += (_, _) => Dispatcher.UIThread.Post(() => window.OpenFiles(files), DispatcherPriority.Background);
        return window;
    }
}
