using Avalonia;
using Avalonia.Headless;
using Clear.Appearance;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(ClearPlayer.App.Tests.TestAppBuilder))]
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace ClearPlayer.App.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        WindowCorners.ForceAppFrame = Environment.GetEnvironmentVariable("CLEAR_TEST_APP_FRAME") == "1";
        return AppBuilder.Configure<global::ClearPlayer.App.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
