using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Saldo.UI.Controls;

/// <summary>
/// Cards side by side while they fit, and stacked when they do not: the layout's one way of
/// adapting a row of cards to a narrow window or a phone. While every card has at least
/// <see cref="MinItemWidth"/> (times its <see cref="WeightProperty">weight</see>) the cards share
/// one row, widths in proportion to their weights; narrower, they wrap into as many equal columns
/// as fit, down to one. Cards in a row are made as tall as the tallest, so their edges line up.
/// </summary>
public sealed class CardRow : Panel
{
    public static readonly StyledProperty<double> MinItemWidthProperty =
        AvaloniaProperty.Register<CardRow, double>(nameof(MinItemWidth), 220);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<CardRow, double>(nameof(Spacing), 14);

    /// <summary>How much of a shared row a card takes, against the others: the Emergency fund's figure is 2, its neighbours 1.</summary>
    public static readonly AttachedProperty<double> WeightProperty =
        AvaloniaProperty.RegisterAttached<CardRow, Control, double>("Weight", 1);

    static CardRow()
    {
        AffectsMeasure<CardRow>(MinItemWidthProperty, SpacingProperty);
        AffectsParentMeasure<CardRow>(WeightProperty);
    }

    public double MinItemWidth
    {
        get => GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public static double GetWeight(Control element) => element.GetValue(WeightProperty);

    public static void SetWeight(Control element, double value) => element.SetValue(WeightProperty, value);

    private IReadOnlyList<Control> Shown => Children.Where(c => c.IsVisible).ToList();

    /// <summary>Each card's place in rows: (row, x, width).</summary>
    private List<(Control Card, int Row, double X, double Width)> Plan(double width)
    {
        var cards = Shown;
        var plan = new List<(Control, int, double, double)>();
        if (cards.Count == 0)
        {
            return plan;
        }

        var weights = cards.Select(c => Math.Max(GetWeight(c), 0.1)).ToList();
        var total = weights.Sum();
        var gaps = Spacing * (cards.Count - 1);
        if (double.IsInfinity(width) || width - gaps >= MinItemWidth * total)
        {
            var share = double.IsInfinity(width) ? MinItemWidth : (width - gaps) / total;
            var x = 0.0;
            for (var i = 0; i < cards.Count; i++)
            {
                plan.Add((cards[i], 0, x, share * weights[i]));
                x += share * weights[i] + Spacing;
            }

            return plan;
        }

        var columns = Math.Max(1, (int)((width + Spacing) / (MinItemWidth + Spacing)));
        var cell = (width - Spacing * (columns - 1)) / columns;
        for (var i = 0; i < cards.Count; i++)
        {
            plan.Add((cards[i], i / columns, i % columns * (cell + Spacing), cell));
        }

        return plan;
    }

    private Dictionary<int, double> _rowHeights = [];

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var hidden in Children.Where(c => !c.IsVisible))
        {
            hidden.Measure(default);
        }

        var plan = Plan(availableSize.Width);
        _rowHeights = [];
        foreach (var (card, row, _, width) in plan)
        {
            card.Measure(new Size(width, double.PositiveInfinity));
            _rowHeights[row] = Math.Max(_rowHeights.GetValueOrDefault(row), card.DesiredSize.Height);
        }

        var rows = _rowHeights.Count;
        var height = _rowHeights.Values.Sum() + Spacing * Math.Max(rows - 1, 0);
        var used = plan.Count == 0 ? 0 : plan.Max(p => p.X + p.Width);
        return new Size(double.IsInfinity(availableSize.Width) ? used : availableSize.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var plan = Plan(finalSize.Width);
        var tops = new Dictionary<int, double>();
        var y = 0.0;
        foreach (var row in plan.Select(p => p.Row).Distinct().Order())
        {
            tops[row] = y;
            y += _rowHeights.GetValueOrDefault(row) + Spacing;
        }

        foreach (var (card, row, x, width) in plan)
        {
            var height = card.VerticalAlignment == VerticalAlignment.Stretch ? _rowHeights.GetValueOrDefault(row) : card.DesiredSize.Height;
            card.Arrange(new Rect(x, tops[row], width, height));
        }

        return finalSize;
    }
}
