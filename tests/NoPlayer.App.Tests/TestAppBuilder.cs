using Avalonia;
using Avalonia.Headless;
using No.Appearance;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(NoPlayer.App.Tests.TestAppBuilder))]
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace NoPlayer.App.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        WindowCorners.ForceAppFrame = Environment.GetEnvironmentVariable("CLEAR_TEST_APP_FRAME") == "1";
        return AppBuilder.Configure<global::NoPlayer.App.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
