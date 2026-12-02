using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Larry.Appearance;

namespace LarryPlayer.App;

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
            return new StartupErrorWindow(error.ToString());
        }

        if (files.Length > 0)
            window.Opened += (_, _) => Dispatcher.UIThread.Post(() => window.OpenFiles(files), DispatcherPriority.Background);
        return window;
    }
}
