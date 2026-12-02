using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace LarryPlayer.App.Controls;

/// <summary>
/// Draws an icon in the inherited foreground color. Geometry is designed on a square grid of
/// <see cref="DesignSize"/> units; at that size one unit is one pixel, so the 1.5 px strokes and the
/// filled shapes stay on the pixel grid.
/// </summary>
public sealed class Icon : Control
{
    private const double StrokeWidth = 1.5;

    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<Icon, Geometry?>(nameof(Data));

    public static readonly StyledProperty<Geometry?> FillDataProperty =
        AvaloniaProperty.Register<Icon, Geometry?>(nameof(FillData));

    public static readonly StyledProperty<double> DesignSizeProperty =
        AvaloniaProperty.Register<Icon, double>(nameof(DesignSize), 20);

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<Icon>();

    static Icon()
    {
        AffectsRender<Icon>(DataProperty, FillDataProperty, DesignSizeProperty, ForegroundProperty);
        WidthProperty.OverrideDefaultValue<Icon>(20);
        HeightProperty.OverrideDefaultValue<Icon>(20);
        IsHitTestVisibleProperty.OverrideDefaultValue<Icon>(false);
    }

    /// <summary>Geometry drawn as a 1.5 px line with round caps and joins.</summary>
    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <summary>Geometry drawn as a filled shape.</summary>
    public Geometry? FillData
    {
        get => GetValue(FillDataProperty);
        set => SetValue(FillDataProperty, value);
    }

    /// <summary>Width and height of the grid the geometry is drawn on.</summary>
    public double DesignSize
    {
        get => GetValue(DesignSizeProperty);
        set => SetValue(DesignSizeProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Foreground is not { } brush || DesignSize <= 0)
            return;
        var scale = Math.Min(Bounds.Width, Bounds.Height) / DesignSize;
        if (scale <= 0)
            return;
        var offset = Matrix.CreateTranslation(
            Math.Round((Bounds.Width - DesignSize * scale) / 2),
            Math.Round((Bounds.Height - DesignSize * scale) / 2));
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * offset))
        {
            if (FillData is { } fill)
                context.DrawGeometry(brush, null, fill);
            if (Data is { } line)
                context.DrawGeometry(null, new Pen(brush, StrokeWidth, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);
        }
    }
}
