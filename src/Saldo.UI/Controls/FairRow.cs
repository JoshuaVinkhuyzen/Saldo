using Avalonia;
using Avalonia.Controls;

namespace Saldo.UI.Controls;

/// <summary>
/// Children side by side in one row, each as wide as it needs plus an equal share of the room
/// left over. When there is not room enough, only the widest are narrowed, to one common width, so
/// a long name of two words ("Emergency fund") takes two lines and the short ones are untouched.
/// The phone's bottom bar: with five destinations and Settings (since Debt, 0.4.0), equal cells cut
/// "Investments" in two while "Debt" sat in more room than it needed.
/// </summary>
public sealed class FairRow : Panel
{
    private double[] _natural = [];

    protected override Size MeasureOverride(Size availableSize)
    {
        var children = Children.Where(c => c.IsVisible).ToList();
        _natural = children
            .Select(c =>
            {
                c.Measure(new Size(double.PositiveInfinity, availableSize.Height));
                return c.DesiredSize.Width;
            })
            .ToArray();

        var widths = Share(_natural, availableSize.Width);
        double height = 0;
        for (var i = 0; i < children.Count; i++)
        {
            children[i].Measure(new Size(widths[i], availableSize.Height));
            height = Math.Max(height, children[i].DesiredSize.Height);
        }

        return new Size(double.IsInfinity(availableSize.Width) ? _natural.Sum() : availableSize.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = Children.Where(c => c.IsVisible).ToList();
        var widths = Share(_natural.Length == children.Count ? _natural : children.Select(c => c.DesiredSize.Width).ToArray(), finalSize.Width);
        double x = 0;
        for (var i = 0; i < children.Count; i++)
        {
            children[i].Arrange(new Rect(x, 0, widths[i], finalSize.Height));
            x += widths[i];
        }

        return finalSize;
    }

    /// <summary>
    /// Each natural width plus an equal part of what is left; or, short of room, the widest capped
    /// at the one width that makes them all fit.
    /// </summary>
    internal static double[] Share(double[] natural, double available)
    {
        var total = natural.Sum();
        if (natural.Length == 0 || double.IsInfinity(available))
        {
            return natural;
        }

        if (total <= available)
        {
            var extra = (available - total) / natural.Length;
            return natural.Select(w => w + extra).ToArray();
        }

        // Narrowest first: each that fits under an even share of what remains keeps its width.
        var remaining = Math.Max(available, 0);
        var cap = 0.0;
        var sorted = natural.Order().ToArray();
        for (var i = 0; i < sorted.Length; i++)
        {
            var even = remaining / (sorted.Length - i);
            if (sorted[i] >= even)
            {
                cap = even;
                break;
            }

            remaining -= sorted[i];
        }

        return natural.Select(w => Math.Min(w, cap)).ToArray();
    }
}
