using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Saldo.UI.Controls;

/// <summary>
/// Saldo's icons, drawn as lines on a 24 × 24 grid. They used to be glyphs of Segoe Fluent Icons,
/// a font only Windows has; drawn, they look the same on a phone, and no icon font or licence
/// has to travel with the app.
/// </summary>
public static class Icons
{
    public static Geometry Edit { get; } = Geometry.Parse("M4,20 L4,16.5 L15.5,5 L19,8.5 L7.5,20 Z M13,7.5 L16.5,11");
    public static Geometry Delete { get; } = Geometry.Parse("M4.5,6.5 L19.5,6.5 M9.5,6.5 L9.5,4 L14.5,4 L14.5,6.5 M6.5,6.5 L7.5,20 L16.5,20 L17.5,6.5 M10.5,10 L10.5,16.5 M13.5,10 L13.5,16.5");
    public static Geometry Close { get; } = Geometry.Parse("M6,6 L18,18 M18,6 L6,18");
    public static Geometry Filter { get; } = Geometry.Parse("M4,5 L20,5 L14,12.5 L14,19 L10,17 L10,12.5 Z");
    public static Geometry Calendar { get; } = Geometry.Parse("M4,6 L20,6 L20,20 L4,20 Z M4,10 L20,10 M8,3.5 L8,7.5 M16,3.5 L16,7.5");
    public static Geometry ChevronRight { get; } = Geometry.Parse("M9,5 L16,12 L9,19");
    public static Geometry ChevronLeft { get; } = Geometry.Parse("M15,5 L8,12 L15,19");
    public static Geometry ChevronDown { get; } = Geometry.Parse("M5,9 L12,16 L19,9");
    public static Geometry Back { get; } = Geometry.Parse("M10,5 L3.5,12 L10,19 M3.5,12 L20.5,12");
    public static Geometry Plus { get; } = Geometry.Parse("M12,5 L12,19 M5,12 L19,12");
    public static Geometry Minus { get; } = Geometry.Parse("M5,12 L19,12");
    public static Geometry Check { get; } = Geometry.Parse("M5,12.5 L10,17.5 L19,7");
    /// <summary>Two arrows chasing each other round: sync (0.6.0).</summary>
    public static Geometry Sync { get; } = Geometry.Parse("M19,12 A7,7 0 0 1 6.5,16.3 M5,12 A7,7 0 0 1 17.5,7.7 M17.5,4 L17.5,7.7 L13.8,7.7 M6.5,20 L6.5,16.3 L10.2,16.3");
    // Three dots (zero-length strokes with round caps): more options.
    public static Geometry More { get; } = Geometry.Parse("M5,12 L5.01,12 M12,12 L12.01,12 M19,12 L19.01,12");
    public static Geometry Search { get; } = Geometry.Parse("M10.5,4 A6.5,6.5 0 1 1 10.49,4 Z M15.3,15.3 L20,20");

    // The destinations.
    public static Geometry Ledger { get; } = Geometry.Parse("M5,4 L19,4 L19,20 L5,20 Z M8.5,8.5 L15.5,8.5 M8.5,12 L15.5,12 M8.5,15.5 L13,15.5");
    public static Geometry Analytics { get; } = Geometry.Parse("M4,20 L20,20 M6.5,20 L6.5,13 M10.5,20 L10.5,8 M14.5,20 L14.5,11 M18.5,20 L18.5,5");
    public static Geometry Investments { get; } = Geometry.Parse("M4,17 L9.5,11.5 L13,15 L20,8 M15,8 L20,8 L20,13");
    /// <summary>Investments' line turned over: what is owed, falling.</summary>
    public static Geometry Debt { get; } = Geometry.Parse("M4,7 L9.5,12.5 L13,9 L20,16 M15,16 L20,16 L20,11");
    public static Geometry EmergencyFund { get; } = Geometry.Parse("M12,3.5 L19.5,6.5 L19.5,11.5 C19.5,16 16,19.5 12,20.5 C8,19.5 4.5,16 4.5,11.5 L4.5,6.5 Z M9,12 L11.2,14.2 L15.5,9.8");
    /// <summary>A cogwheel: eight square-cut teeth round a ring, with a hole in the middle.</summary>
    public static Geometry Settings { get; } = Geometry.Parse("M10.27,4.80 L10.58,2.51 L13.42,2.51 L13.73,4.80 A7.4,7.4 0 0 1 15.87,5.69 L17.71,4.28 L19.72,6.29 L18.31,8.13 A7.4,7.4 0 0 1 19.20,10.27 L21.49,10.58 L21.49,13.42 L19.20,13.73 A7.4,7.4 0 0 1 18.31,15.87 L19.72,17.71 L17.71,19.72 L15.87,18.31 A7.4,7.4 0 0 1 13.73,19.20 L13.42,21.49 L10.58,21.49 L10.27,19.20 A7.4,7.4 0 0 1 8.13,18.31 L6.29,19.72 L4.28,17.71 L5.69,15.87 A7.4,7.4 0 0 1 4.80,13.73 L2.51,13.42 L2.51,10.58 L4.80,10.27 A7.4,7.4 0 0 1 5.69,8.13 L4.28,6.29 L6.29,4.28 L8.13,5.69 A7.4,7.4 0 0 1 10.27,4.80 Z M12,9 A3,3 0 1 1 11.99,9 Z");

    /// <summary>The icon of a page, by its key ("Ledger", "EmergencyFund").</summary>
    public static Geometry ForPage(string? key) => key switch
    {
        "Analytics" => Analytics,
        "Investments" => Investments,
        "Debt" => Debt,
        "EmergencyFund" => EmergencyFund,
        "Settings" => Settings,
        _ => Ledger,
    };
}

/// <summary>
/// One of <see cref="Icons"/>, stroked in the foreground colour and scaled to the control's size
/// (16 by default). Decoration: the button or label it sits in says what it does.
/// </summary>
public sealed class Icon : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<Icon, Geometry?>(nameof(Data));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextBlock.ForegroundProperty.AddOwner<Icon>();

    public static readonly StyledProperty<double> ThicknessProperty =
        AvaloniaProperty.Register<Icon, double>(nameof(Thickness), 1.7);

    static Icon()
    {
        AffectsRender<Icon>(DataProperty, ForegroundProperty, ThicknessProperty);
        WidthProperty.OverrideDefaultValue<Icon>(16);
        HeightProperty.OverrideDefaultValue<Icon>(16);
        IsHitTestVisibleProperty.OverrideDefaultValue<Icon>(false);
    }

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <summary>The colour: inherited from the text around it, like a glyph's.</summary>
    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    /// <summary>The line's width on the 24-unit grid.</summary>
    public double Thickness
    {
        get => GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Data is not { } data || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        var scale = Math.Min(Bounds.Width, Bounds.Height) / 24;
        var offset = new Vector((Bounds.Width - 24 * scale) / 2, (Bounds.Height - 24 * scale) / 2);
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offset)))
        {
            context.DrawGeometry(null, new Pen(Foreground ?? Brushes.Gray, Thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), data);
        }
    }
}
