using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace ClearPlayer.App.Controls;

/// <summary>Draws a 24 x 24 icon in the inherited foreground color.</summary>
public sealed class Icon : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<Icon, Geometry?>(nameof(Data));

    public static readonly StyledProperty<Geometry?> FillDataProperty =
        AvaloniaProperty.Register<Icon, Geometry?>(nameof(FillData));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<Icon>();

    static Icon()
    {
        AffectsRender<Icon>(DataProperty, FillDataProperty, ForegroundProperty);
        WidthProperty.OverrideDefaultValue<Icon>(20);
        HeightProperty.OverrideDefaultValue<Icon>(20);
        IsHitTestVisibleProperty.OverrideDefaultValue<Icon>(false);
    }

    /// <summary>Geometry drawn as a rounded line.</summary>
    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <summary>Geometry drawn as a filled shape with softened corners.</summary>
    public Geometry? FillData
    {
        get => GetValue(FillDataProperty);
        set => SetValue(FillDataProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Foreground is not { } brush)
            return;
        var scale = Math.Min(Bounds.Width, Bounds.Height) / 24;
        if (scale <= 0)
            return;
        var offset = Matrix.CreateTranslation((Bounds.Width - 24 * scale) / 2, (Bounds.Height - 24 * scale) / 2);
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * offset))
        {
            if (FillData is { } fill)
                context.DrawGeometry(brush, new Pen(brush, 1.5, lineJoin: PenLineJoin.Round), fill);
            if (Data is { } line)
                context.DrawGeometry(null, new Pen(brush, 1.8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);
        }
    }
}
