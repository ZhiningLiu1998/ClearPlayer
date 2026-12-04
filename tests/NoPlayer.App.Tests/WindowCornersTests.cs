using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using No.Appearance;
using Xunit;

namespace No.Appearance.Tests;

public sealed class WindowCornersTests
{
    [Theory]
    [InlineData(false, false, GraphicsCapability.Hardware, WindowCornerMode.None)]
    [InlineData(false, true, GraphicsCapability.Hardware, WindowCornerMode.None)]
    [InlineData(true, false, GraphicsCapability.Hardware, WindowCornerMode.AppFrame)]
    [InlineData(true, false, GraphicsCapability.SoftwareOnly, WindowCornerMode.AppFrame)]
    [InlineData(true, false, GraphicsCapability.Unknown, WindowCornerMode.AppFrame)]
    [InlineData(true, true, GraphicsCapability.Hardware, WindowCornerMode.SystemRounding)]
    [InlineData(true, true, GraphicsCapability.SoftwareOnly, WindowCornerMode.AppFrame)]
    [InlineData(true, true, GraphicsCapability.Unknown, WindowCornerMode.AppFrame)]
    public void UnsupportedSystemCornersUseAnAppFrame(
        bool windows, bool windows11, GraphicsCapability graphics, WindowCornerMode expected)
    {
        Assert.Equal(expected, WindowCorners.ChooseMode(windows, windows11, graphics));
    }

    [AvaloniaFact]
    public void AppFrameKeepsItsTitleAndContentInsideTheRoundedOutline()
    {
        using var session = new FrameSession();
        var window = session.Window;
        var frame = Part<Border>(window, "PART_Frame");
        var title = Part<TextBlock>(window, "PART_Title");
        var content = Assert.IsType<Border>(window.Content);
        var contentOrigin = content.TranslatePoint(default, window);

        Assert.Equal(WindowCornerMode.AppFrame, WindowCorners.ModeOf(window));
        Assert.Equal(new CornerRadius(8), frame.CornerRadius);
        Assert.True(frame.ClipToBounds);
        Assert.Equal("Frame test", title.Text);
        Assert.Equal("WindowTitleText", AutomationProperties.GetAutomationId(title));
        Assert.NotNull(contentOrigin);
        Assert.InRange(contentOrigin.Value.X, 0, 2);
        Assert.InRange(contentOrigin.Value.Y, 31, 34);
        Assert.True(content.Bounds.Width > 470);
        Assert.True(contentOrigin.Value.Y + content.Bounds.Height <= window.ClientSize.Height);
        Assert.True(CaptionButton(window, "WindowMinimizeButton").IsVisible);
        Assert.True(CaptionButton(window, "WindowMaximizeButton").IsVisible);
        Assert.True(CaptionButton(window, "WindowCloseButton").IsVisible);
    }

    [AvaloniaTheory]
    [InlineData(WindowState.Normal)]
    [InlineData(WindowState.Maximized)]
    public void CaptionSurfacesExposeDragAndButtonRolesWithoutMakingContentDraggable(WindowState state)
    {
        using var session = new FrameSession();
        var window = session.Window;
        window.WindowState = state;
        Flush();
        window.UpdateLayout();
        // Hit testing reads the compositor's scene; wait for the new frame after the border changes.
        using var renderedFrame = window.CaptureRenderedFrame();
        Assert.NotNull(renderedFrame);

        var titleBar = Part<Grid>(window, "PART_TitleBar");
        AssertHitRole(titleBar, titleBar.Bounds.Width / 2, titleBar.Bounds.Height / 2, 2);
        var title = Part<TextBlock>(window, "PART_Title");
        AssertHitRole(title, title.Bounds.Width / 2, title.Bounds.Height / 2, 2);

        foreach (var (id, code) in new[]
        {
            ("WindowMinimizeButton", 8), ("WindowMaximizeButton", 9), ("WindowCloseButton", 20)
        })
        {
            var button = CaptionButton(window, id);
            foreach (var x in new[] { 1, button.Bounds.Width / 2, button.Bounds.Width - 1 })
                AssertHitRole(button, x, button.Bounds.Height / 2, code);
        }

        var content = Assert.IsType<Border>(window.Content);
        AssertHitRole(content, content.Bounds.Width / 2, content.Bounds.Height / 2, 1);

        void AssertHitRole(Control surface, double x, double y, int expected)
        {
            var point = surface.TranslatePoint(new Point(x, y), window);
            Assert.NotNull(point);
            var hit = window.GetVisualAt(point.Value,
                visual => visual is not IInputElement input || input.IsHitTestVisible && input.IsEffectivelyVisible);
            Assert.NotNull(hit);
            var actual = (int)Win32Properties.GetNonClientHitTestResult(hit);
            Assert.True(actual == expected,
                $"{state}: {surface.Name} at local ({x}, {y}), window {point.Value}, bounds {surface.Bounds}; " +
                $"hit {hit.GetType().Name}#{hit.Name}, role {actual}, expected {expected}.");
        }
    }

    [AvaloniaFact]
    public void RestoredCloseAndAdjacentContentUseClientInput()
    {
        using var session = new FrameSession();
        var window = session.Window;
        using var renderedFrame = window.CaptureRenderedFrame();
        Assert.NotNull(renderedFrame);
        var close = CaptionButton(window, "WindowCloseButton");
        foreach (var x in new[] { 1, close.Bounds.Width / 2, close.Bounds.Width - 1 })
        {
            var closePoint = close.TranslatePoint(new Point(x, close.Bounds.Height / 2), window);
            Assert.NotNull(closePoint);
            Assert.Equal(1, WindowCorners.HitTestRestoredFrame(window, closePoint.Value,
                topRows: false, edgeZone: x == close.Bounds.Width - 1));
        }
        var closeTop = close.TranslatePoint(new Point(close.Bounds.Width / 2, 1), window);
        Assert.NotNull(closeTop);
        // The top resize band stays native across all three caption buttons.
        Assert.Null(WindowCorners.HitTestRestoredFrame(window, closeTop.Value,
            topRows: true, edgeZone: false));

        var content = Assert.IsType<Border>(window.Content);
        var contentPoint = content.TranslatePoint(new Point(content.Bounds.Width - 1, 16), window);
        Assert.NotNull(contentPoint);
        Assert.Equal(1, WindowCorners.HitTestRestoredFrame(window, contentPoint.Value,
            topRows: false, edgeZone: true));
        Assert.Null(WindowCorners.HitTestRestoredFrame(window, new Point(-1, -1),
            topRows: false, edgeZone: true));
    }

    [AvaloniaTheory]
    [InlineData(0, 180, 10)]
    [InlineData(479, 180, 11)]
    [InlineData(240, 379, 15)]
    [InlineData(1, 180, 1)]
    [InlineData(478, 180, 1)]
    [InlineData(240, 378, 1)]
    public void OnlyTheHairlineResizesWhileAdjacentContentReceivesInput(double x, double y, int expected)
    {
        using var session = new FrameSession();
        using var renderedFrame = session.Window.CaptureRenderedFrame();
        Assert.NotNull(renderedFrame);
        Assert.Equal(expected, WindowCorners.HitTestRestoredFrame(session.Window, new Point(x, y),
            topRows: false, edgeZone: true));
    }

    [AvaloniaFact]
    public void CaptionMaximizeAndRestoreKeepContentUsableAndRestoreCorners()
    {
        using var session = new FrameSession();
        var window = session.Window;
        var maximize = CaptionButton(window, "WindowMaximizeButton");

        Click(maximize);
        Assert.Equal(WindowState.Maximized, window.WindowState);
        Assert.Equal(default, Part<Border>(window, "PART_Frame").CornerRadius);
        Assert.True(Part<Grid>(window, "PART_TitleBar").IsVisible);
        Assert.Equal("Restore", AutomationProperties.GetName(maximize));

        Click(maximize);
        Assert.Equal(WindowState.Normal, window.WindowState);
        Assert.Equal(new CornerRadius(8), Part<Border>(window, "PART_Frame").CornerRadius);
        Assert.Equal("Maximize", AutomationProperties.GetName(maximize));
    }

    [AvaloniaFact]
    public void FullscreenRemovesTheCaptionAndFrameThenRestoresThem()
    {
        using var session = new FrameSession();
        var window = session.Window;
        window.WindowState = WindowState.FullScreen;
        Flush();

        Assert.False(Part<Grid>(window, "PART_TitleBar").IsVisible);
        Assert.Equal(default, Part<Border>(window, "PART_Frame").CornerRadius);
        Assert.Equal(default, Part<Border>(window, "PART_Frame").BorderThickness);
        Assert.Equal(new Point(0, 0), Assert.IsType<Border>(window.Content).TranslatePoint(default, window));

        window.WindowState = WindowState.Normal;
        Flush();
        Assert.True(Part<Grid>(window, "PART_TitleBar").IsVisible);
        Assert.Equal(new CornerRadius(8), Part<Border>(window, "PART_Frame").CornerRadius);
    }

    [AvaloniaFact]
    public void NonResizableDialogsExposeOnlyTheCloseCaptionButton()
    {
        using var session = new FrameSession(dialog: true);
        var window = session.Window;

        Assert.False(CaptionButton(window, "WindowMinimizeButton").IsVisible);
        Assert.False(CaptionButton(window, "WindowMaximizeButton").IsVisible);
        var close = CaptionButton(window, "WindowCloseButton");
        Assert.True(close.IsVisible);
        Assert.True(close.IsEnabled);
        Click(close);
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public void RenderedFrameHasTransparentAntialiasedCornersAndAnOpaqueCaption()
    {
        using var session = new FrameSession();
        // Headless CaptureRenderedFrame labels its buffer opaque, losing alpha when saved as PNG.
        using var image = new RenderTargetBitmap(
            PixelSize.FromSize(session.Window.ClientSize, session.Window.RenderScaling),
            new Vector(96, 96) * session.Window.RenderScaling);
        image.Render(session.Window);
        using var encoded = new MemoryStream();
        image.Save(encoded);
        encoded.Position = 0;
        using var bitmap = SkiaSharp.SKBitmap.Decode(encoded);
        Assert.NotNull(bitmap);

        var directory = Environment.GetEnvironmentVariable("CLEAR_APPEARANCE_TEST_ARTIFACTS");
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
            image.Save(Path.Combine(directory, "app-frame-alpha.png"));
            File.WriteAllText(Path.Combine(directory, "app-frame-alpha.json"),
                System.Text.Json.JsonSerializer.Serialize(new
                {
                    captureMethod = nameof(RenderTargetBitmap),
                    transparency = session.Window.ActualTransparencyLevel.ToString(),
                    alphaType = bitmap.AlphaType.ToString(),
                    cornerAlpha = bitmap.GetPixel(0, 0).Alpha,
                    captionAlpha = bitmap.GetPixel(bitmap.Width / 2, 16).Alpha,
                    windowBackground = session.Window.Background?.ToString(),
                    frameBackground = Part<Border>(session.Window, "PART_Frame").Background?.ToString()
                }));
        }

        Assert.Equal(0, bitmap.GetPixel(0, 0).Alpha);
        Assert.Equal(0, bitmap.GetPixel(bitmap.Width - 1, 0).Alpha);
        Assert.Equal(0, bitmap.GetPixel(0, bitmap.Height - 1).Alpha);
        Assert.Equal(0, bitmap.GetPixel(bitmap.Width - 1, bitmap.Height - 1).Alpha);
        Assert.Equal(255, bitmap.GetPixel(bitmap.Width / 2, 16).Alpha);
        Assert.Equal(255, bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2).Alpha);
        Assert.Contains(
            from y in Enumerable.Range(0, 8)
            from x in Enumerable.Range(0, 8)
            select bitmap.GetPixel(x, y).Alpha,
            alpha => alpha is > 0 and < 255);

    }

    // The drawn title bar shows the window icon's frame for its 16 px at the window's scaling, and again on a screen
    // with another scaling; the app's own icons, whichever app runs these tests.
    [AvaloniaFact]
    public void TheTitleBarIconTakesTheFrameForEachScaling()
    {
        var app = typeof(WindowCorners).Assembly.GetName().Name!;
        using var session = new FrameSession(icon: new AppIconAssets(app, app.ToLowerInvariant()).GetWindowIcon(AppIconStyle.Simple));
        var icon = Part<Image>(session.Window, "PART_Icon");
        Assert.True(icon.IsVisible);
        foreach (var (scaling, pixels) in new[] { (1.0, 16), (1.5, 24), (1.75, 28), (2.0, 32), (1.0, 16) })
        {
            ScreenScaling.Set(session.Window, scaling);
            Flush();
            Assert.Equal(new PixelSize(pixels, pixels), Assert.IsAssignableFrom<Bitmap>(icon.Source).PixelSize);
        }
        Assert.True(icon.IsVisible);
    }

    private static T Part<T>(Window window, string name) where T : Control =>
        Assert.Single(window.GetVisualDescendants().OfType<T>(), control => control.Name == name);

    private static Button CaptionButton(Window window, string id) =>
        Assert.Single(window.GetVisualDescendants().OfType<Button>(),
            button => AutomationProperties.GetAutomationId(button) == id);

    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Flush();
    }

    private static void Flush()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class FrameSession : IDisposable
    {
        private readonly bool _previousForce = WindowCorners.ForceAppFrame;

        public Window Window { get; }

        public FrameSession(bool dialog = false, WindowIcon? icon = null)
        {
            WindowCorners.ForceAppFrame = true;
            try
            {
                Window = new Window
                {
                    Title = "Frame test",
                    Icon = icon,
                    Width = 480,
                    Height = 380,
                    CanResize = !dialog,
                    CanMinimize = !dialog,
                    TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
                    TransparencyBackgroundFallback = Brushes.Transparent,
                    Background = Brushes.White,
                    Content = new Border { Background = Brushes.LightBlue }
                };
                WindowCorners.Attach(Window);
                Window.Show();
                Flush();
            }
            finally
            {
                WindowCorners.ForceAppFrame = _previousForce;
            }
        }

        public void Dispose()
        {
            Window.Close();
            Flush();
        }
    }
}
