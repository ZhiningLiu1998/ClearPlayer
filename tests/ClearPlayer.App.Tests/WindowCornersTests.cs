using Avalonia;
using Avalonia.Controls;
using Clear.Appearance;
using Xunit;

namespace Clear.Appearance.Tests;

public sealed class WindowCornersTests
{
    [Theory]
    [InlineData(false, false, GraphicsCapability.Hardware, WindowCornerMode.None)]
    [InlineData(false, true, GraphicsCapability.Hardware, WindowCornerMode.None)]
    [InlineData(true, false, GraphicsCapability.Hardware, WindowCornerMode.Region)]
    [InlineData(true, false, GraphicsCapability.SoftwareOnly, WindowCornerMode.Region)]
    [InlineData(true, false, GraphicsCapability.Unknown, WindowCornerMode.Region)]
    [InlineData(true, true, GraphicsCapability.Hardware, WindowCornerMode.SystemRounding)]
    [InlineData(true, true, GraphicsCapability.SoftwareOnly, WindowCornerMode.Region)]
    [InlineData(true, true, GraphicsCapability.Unknown, WindowCornerMode.Region)]
    public void NormalWindowsRoundWithoutReplacingSupportedSystemCorners(
        bool windows, bool windows11, GraphicsCapability graphics, WindowCornerMode expected)
    {
        Assert.Equal(expected, WindowCorners.ChooseMode(windows, windows11, graphics, WindowState.Normal));
    }

    [Theory]
    [InlineData(WindowState.Maximized)]
    [InlineData(WindowState.FullScreen)]
    [InlineData(WindowState.Minimized)]
    public void ScreenEdgesAndMinimizedWindowsNeverKeepARegion(WindowState state)
    {
        foreach (var graphics in Enum.GetValues<GraphicsCapability>())
        {
            Assert.Equal(WindowCornerMode.None, WindowCorners.ChooseMode(true, false, graphics, state));
            Assert.Equal(WindowCornerMode.None, WindowCorners.ChooseMode(true, true, graphics, state));
        }
    }

    [Theory]
    [InlineData(120, 80)]
    [InlineData(-1200, -800)]
    public void VisibleCornersExcludeInvisibleResizeBordersOnAnyMonitor(int x, int y)
    {
        var outer = new PixelRect(x, y, 1056, 678);
        var visible = new PixelRect(x + 8, y, 1040, 670);

        Assert.Equal(new PixelRect(8, 0, 1040, 670), WindowCorners.VisibleFrameInWindow(outer, visible));
    }

    [Fact]
    public void MissingFrameInformationUsesTheWholeWindow()
    {
        var outer = new PixelRect(-200, 40, 480, 380);

        Assert.Equal(new PixelRect(0, 0, 480, 380), WindowCorners.VisibleFrameInWindow(outer, default));
        Assert.Equal(new PixelRect(0, 0, 480, 380),
            WindowCorners.VisibleFrameInWindow(outer, new PixelRect(1000, 1000, 50, 50)));
    }

    [Fact]
    public void FrameBoundsAreClippedToTheActualWindow()
    {
        Assert.Equal(new PixelRect(0, 0, 480, 380),
            WindowCorners.VisibleFrameInWindow(new PixelRect(100, 100, 480, 380),
                new PixelRect(90, 90, 500, 400)));
    }

    [Theory]
    [InlineData(1, 8)]
    [InlineData(1.25, 10)]
    [InlineData(1.5, 12)]
    [InlineData(2, 16)]
    public void WindowRadiusFollowsDisplayScaling(double scaling, int pixels)
    {
        Assert.Equal(pixels, WindowCorners.RadiusInPixels(scaling));
    }
}
