using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Saldo.UI.Controls;

/// <summary>
/// A small flag beside a language's name: <c>&lt;controls:FlagIcon Code="{Binding Flag}" /&gt;</c>.
/// The flags are drawings in <c>Themes/Flags.axaml</c> (made by <c>tools/flags.py</c>), keyed
/// <c>Flag.&lt;ISO 3166 code&gt;</c>. Drawn, not built: rounded corners, a hairline in the theme's
/// line colour so a white flag still shows on a white card, and faded when its language cannot be
/// chosen yet. It is decoration: the name beside it says which language it is.
/// </summary>
public sealed class FlagIcon : Control
{
    private const double Radius = 2;

    public static readonly StyledProperty<string?> CodeProperty =
        AvaloniaProperty.Register<FlagIcon, string?>(nameof(Code));

    public static readonly StyledProperty<IBrush?> OutlineProperty =
        AvaloniaProperty.Register<FlagIcon, IBrush?>(nameof(Outline));

    static FlagIcon()
    {
        AffectsRender<FlagIcon>(CodeProperty, OutlineProperty);
        WidthProperty.OverrideDefaultValue<FlagIcon>(21);
        HeightProperty.OverrideDefaultValue<FlagIcon>(14);
    }

    public string? Code
    {
        get => GetValue(CodeProperty);
        set => SetValue(CodeProperty, value);
    }

    public IBrush? Outline
    {
        get => GetValue(OutlineProperty);
        set => SetValue(OutlineProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (string.IsNullOrEmpty(Code) || !this.TryFindResource("Flag." + Code, out var found) || found is not IImage flag)
        {
            return;
        }

        var box = new Rect(Bounds.Size);
        using (context.PushClip(new RoundedRect(box, Radius)))
        {
            context.DrawImage(flag, box);
        }

        if (Outline is not null)
        {
            context.DrawRectangle(null, new Pen(Outline, 1), box.Deflate(0.5), Radius, Radius);
        }
    }
}
