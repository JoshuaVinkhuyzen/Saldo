using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace Saldo.UI.Controls;

/// <summary>
/// Marks the part of a page a guide step points at: <c>controls:Guide.Key="ledger.add"</c>. The
/// steps themselves (<c>Services/Guides</c> in Presentation) name these keys. Renaming a marked
/// element without its key silently drops that step's spotlight (known problem 12).
/// </summary>
public static class Guide
{
    public static readonly AttachedProperty<string?> KeyProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Key", typeof(Guide));

    public static string? GetKey(Control element) => element.GetValue(KeyProperty);

    public static void SetKey(Control element, string? value) => element.SetValue(KeyProperty, value);
}

/// <summary>
/// Fills a shape with a theme colour named by data: <c>controls:Paint.Fill="{Binding BrushKey}"</c>.
/// A view model may say which colour a part is ("Accent", "Expense") but never hold the colour;
/// this looks the key up as a resource and keeps following it when the theme changes.
/// </summary>
public static class Paint
{
    public static readonly AttachedProperty<string?> FillProperty =
        AvaloniaProperty.RegisterAttached<Shape, string?>("Fill", typeof(Paint));

    private static readonly ConditionalWeakTable<Shape, IDisposable> Bindings = [];

    static Paint()
    {
        FillProperty.Changed.AddClassHandler<Shape>((shape, e) =>
        {
            if (Bindings.TryGetValue(shape, out var old))
            {
                old.Dispose();
                Bindings.Remove(shape);
            }

            if (e.NewValue is string { Length: > 0 } key)
            {
                Bindings.Add(shape, shape.Bind(Shape.FillProperty, shape.GetResourceObservable(key, v => v as IBrush)));
            }
        });
    }

    public static string? GetFill(Shape element) => element.GetValue(FillProperty);

    public static void SetFill(Shape element, string? value) => element.SetValue(FillProperty, value);
}
