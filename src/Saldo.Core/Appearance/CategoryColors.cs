namespace Saldo.Core.Appearance;

/// <summary>
/// Supplies the colour a new category starts with. The user can change it afterwards, so this only
/// has to produce a sensible, stable default rather than a final answer.
///
/// An honest note on what colour can and cannot do here. Categories are user-created and unbounded,
/// so no palette can keep every pair of them distinguishable — checked with a contrast/colour-vision
/// validator, even four arbitrary hues fail to stay apart for deuteranopia, and six fail for normal
/// colour vision too. **Colour is therefore decoration and recall, never the identifier.** Every
/// place a category colour appears, its name appears beside it. The sequence below is ordered so the
/// first several are as far apart as this constraint allows; past that it reuses the same hues at a
/// different lightness, which at least keeps neighbours in a long list from looking identical.
/// </summary>
public static class CategoryColors
{
    /// <summary>Base hues, spread around the wheel at a consistent lightness and chroma.</summary>
    private static readonly string[] Wheel =
    [
        "#00806B", // teal
        "#D2600F", // orange
        "#1C6EDB", // blue
        "#C92A64", // magenta
        "#6E8C00", // olive
        "#8A4FD6", // violet
        "#A8601F", // brown
        "#0F7FA8", // cyan
    ];

    /// <summary>Lightness variants applied once the wheel has been used up.</summary>
    private static readonly double[] Shades = [1.0, 0.72, 1.28];

    public static string Default => Wheel[0];

    /// <summary>
    /// The colour for the <paramref name="index"/>-th category, counting from zero. Deterministic, so
    /// the same position always yields the same colour.
    /// </summary>
    public static string ForIndex(int index)
    {
        if (index < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "Index cannot be negative.");
        }

        var hue = Wheel[index % Wheel.Length];
        var shade = Shades[(index / Wheel.Length) % Shades.Length];

        return shade == 1.0 ? hue : Scale(hue, shade);
    }

    /// <summary>True when the text is a '#rrggbb' colour. Case-insensitive; the short form is not accepted.</summary>
    public static bool IsValid(string? color)
    {
        if (color is null || color.Length != 7 || color[0] != '#')
        {
            return false;
        }

        for (var i = 1; i < 7; i++)
        {
            if (!Uri.IsHexDigit(color[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static string Scale(string hex, double factor)
    {
        var r = Clamp(System.Convert.ToInt32(hex.Substring(1, 2), 16) * factor);
        var g = Clamp(System.Convert.ToInt32(hex.Substring(3, 2), 16) * factor);
        var b = Clamp(System.Convert.ToInt32(hex.Substring(5, 2), 16) * factor);

        return $"#{r:X2}{g:X2}{b:X2}";
    }

    private static int Clamp(double value) => (int)Math.Round(Math.Clamp(value, 0, 255));
}
