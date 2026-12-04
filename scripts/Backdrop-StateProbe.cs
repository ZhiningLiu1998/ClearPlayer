// Test-only entry point. Loads the packaged application's original AppBuilder,
// App, styles and default MainWindow on the native desktop without changing them.
using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Threading;

internal static class BackdropStateProbe
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length != 2 && args.Length != 4)
        {
            Console.Error.WriteLine("Expected the application assembly, report path and optional window X/Y.");
            return 1;
        }
        var reportPath = Path.GetFullPath(args[1]);
        var timer = Stopwatch.StartNew();
        Console.WriteLine("Starting the packaged AppBuilder.");
        try
        {
            var app = Assembly.LoadFrom(Path.GetFullPath(args[0]));
            var build = app.EntryPoint?.DeclaringType?.GetMethod(
                "BuildAvaloniaApp", BindingFlags.Public | BindingFlags.Static)
                ?? throw new InvalidOperationException("The package has no original AppBuilder entry point.");
            var builder = (AppBuilder)build.Invoke(null, null)!;
            builder.SetupWithClassicDesktopLifetime(Array.Empty<string>());
            Console.WriteLine($"Application initialized after {timer.Elapsed.TotalSeconds:F2} seconds.");
            var lifetime = (ClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
            var window = lifetime.MainWindow ?? throw new InvalidOperationException("The app created no main window.");
            if (args.Length == 4)
            {
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Position = new PixelPoint(int.Parse(args[2]), int.Parse(args[3]));
            }
            window.Opened += (_, _) => DispatcherTimer.RunOnce(() =>
            {
                try
                {
                    Console.WriteLine($"Reading the visible window after {timer.Elapsed.TotalSeconds:F2} seconds.");
                    var backdrop = window.GetType().GetProperty("Backdrop")?.GetValue(window)
                        ?? throw new InvalidOperationException("The main window exposes no backdrop state.");
                    object? Read(string property) => backdrop.GetType().GetProperty(property)?.GetValue(backdrop);
                    var strength = window.FindControl<Slider>("GlassStrengthSlider")
                        ?? throw new InvalidOperationException("The window has no glass-strength slider.");
                    var background = window.Background as ISolidColorBrush;
                    Write(reportPath, new
                    {
                        host = "test entry point using the packaged original AppBuilder and production App; not the original exe process",
                        application = app.GetName().Name,
                        applicationVersion = app.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
                        environment = ReadEnvironment(app, window),
                        windowVisible = window.IsVisible,
                        theme = window.ActualThemeVariant.ToString(),
                        availability = Read("Availability")?.ToString(),
                        preferred = Read("Preferred"),
                        intensity = Read("Intensity"),
                        style = Read("Style")?.ToString(),
                        isActive = Read("IsActive"),
                        glassClass = window.Classes.Contains("glass"),
                        liquidClass = window.Classes.Contains("liquid"),
                        actualTransparency = window.ActualTransparencyLevel.ToString(),
                        requestedTransparency = window.TransparencyLevelHint.Select(level => level.ToString()).ToArray(),
                        requestsBlur = window.TransparencyLevelHint.Any(level =>
                            level == WindowTransparencyLevel.AcrylicBlur || level == WindowTransparencyLevel.Blur),
                        backgroundColor = background?.Color.ToString(),
                        backgroundAlpha = background?.Color.A,
                        strengthVisible = strength.IsVisible,
                        strengthEnabled = strength.IsEnabled,
                        strengthValue = strength.Value
                    });
                    window.Close();
                }
                catch (Exception error)
                {
                    Write(reportPath, new { error = error.ToString() });
                    lifetime.Shutdown(1);
                }
            }, TimeSpan.FromMilliseconds(350));
            return lifetime.Start(Array.Empty<string>());
        }
        catch (Exception error)
        {
            Write(reportPath, new { error = error.ToString() });
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void Write(string path, object value) =>
        File.WriteAllText(path, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));

    private static object ReadEnvironment(Assembly app, Window window)
    {
        var hwnd = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        var monitor = OperatingSystem.IsWindows() ? MonitorFromWindow(hwnd, 2) : IntPtr.Zero;
        var policy = app.GetType("No.Appearance.SystemBackdropPolicy")!;
        // Inspect the production decision and its cached inputs, without substituting a policy.
        var capability = OperatingSystem.IsWindows()
            ? policy.GetMethod("ReadWindowsGraphics", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object[] { window })?.ToString()
            : "not applicable";
        var adapters = policy.GetField("s_adapters", BindingFlags.NonPublic | BindingFlags.Static)!
            .GetValue(null) as IEnumerable;
        return new
        {
            machineName = Environment.MachineName,
            processId = Environment.ProcessId,
            sessionId = Process.GetCurrentProcess().SessionId,
            windowHandle = Handle(hwnd),
            monitorHandle = Handle(monitor),
            x = window.Position.X,
            y = window.Position.Y,
            graphicsCapability = capability,
            adapterSource = "production cached DXGI adapters and outputs",
            adapters = adapters?.Cast<object>().Select(adapter =>
            {
                object Read(string name) => adapter.GetType().GetProperty(name)!.GetValue(adapter)!;
                var outputs = ((IEnumerable)Read("Monitors")).Cast<IntPtr>().ToArray();
                return new
                {
                    vendorId = (uint)Read("VendorId"),
                    deviceId = (uint)Read("DeviceId"),
                    flags = (uint)Read("Flags"),
                    outputMonitors = outputs.Select(Handle).ToArray(),
                    drivesWindowMonitor = monitor != IntPtr.Zero && outputs.Contains(monitor)
                };
            }).ToArray()
        };
    }

    private static string Handle(IntPtr value) => "0x" + value.ToInt64().ToString("X");

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
}
