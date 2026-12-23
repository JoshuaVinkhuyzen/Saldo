using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Saldo.Presentation.ViewModels;
using Saldo.UI.Converters;

namespace Saldo.UI.Controls;

/// <summary>Finds a theme colour by its key from code, so drawn charts follow the theme.</summary>
internal static class ThemeColors
{
    public static IBrush Brush(Control control, string key) =>
        control.TryFindResource(key, control.ActualThemeVariant, out var found) && found is IBrush brush ? brush : Brushes.Gray;
}

/// <summary>A control that draws itself in theme colours, and redraws when the theme changes.</summary>
public abstract class ThemedChart : Control
{
    protected ThemedChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    protected IBrush Colour(string key) => ThemeColors.Brush(this, key);

    /// <summary>
    /// Redraws whenever <paramref name="list"/> changes, not only when another list is bound: a
    /// page fills the same collection on every load.
    /// </summary>
    protected void Follow(object? oldList, object? newList)
    {
        if (oldList is INotifyCollectionChanged old)
        {
            old.CollectionChanged -= OnListChanged;
        }

        if (newList is INotifyCollectionChanged list)
        {
            list.CollectionChanged += OnListChanged;
        }
    }

    private void OnListChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();
}

/// <summary>
/// The Emergency fund's "where the number comes from": one bar split into its parts, each in its
/// theme colour (<see cref="BreakdownPart.BrushKey"/>), parts left out of the figure drawn faint.
/// The names and amounts are written beside it, so colour never carries meaning alone.
/// </summary>
public sealed class ShareBar : ThemedChart
{
    public static readonly StyledProperty<IReadOnlyList<BreakdownPart>?> PartsProperty =
        AvaloniaProperty.Register<ShareBar, IReadOnlyList<BreakdownPart>?>(nameof(Parts));

    static ShareBar()
    {
        AffectsRender<ShareBar>(PartsProperty);
        PartsProperty.Changed.AddClassHandler<ShareBar>((bar, e) => bar.Follow(e.OldValue, e.NewValue));
    }

    public IReadOnlyList<BreakdownPart>? Parts
    {
        get => GetValue(PartsProperty);
        set => SetValue(PartsProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Parts is not { Count: > 0 } parts || Bounds.Width <= 0)
        {
            return;
        }

        var shown = parts.Where(p => p.Share > 0).ToList();
        var gaps = Math.Max(shown.Count - 1, 0) * 2;
        var width = Math.Max(Bounds.Width - gaps, 0);
        var x = 0.0;
        for (var i = 0; i < shown.Count; i++)
        {
            var part = shown[i];
            var w = part.Share * width;
            var rect = new Rect(x, 0, w, Bounds.Height);
            using (context.PushOpacity(part.IsCounted ? 1 : 0.35))
            {
                // Rounded at the bar's two ends only.
                var radius = new CornerRadius(i == 0 ? 4 : 0, i == shown.Count - 1 ? 4 : 0, i == shown.Count - 1 ? 4 : 0, i == 0 ? 4 : 0);
                context.DrawRectangle(Colour(part.BrushKey), null, new RoundedRect(rect, radius));
            }

            x += w + 2;
        }
    }
}

/// <summary>
/// Month by month: each month's everyday spending, its one-offs stacked on top (faint when they
/// are not counted), and the monthly average as a dashed line. Heights are fractions from the view
/// model; one drawn element for all the bars.
/// </summary>
public sealed class SliceChart : ThemedChart
{
    private const double MaxBarWidth = 44;

    public static readonly StyledProperty<IReadOnlyList<SliceBar>?> SlicesProperty =
        AvaloniaProperty.Register<SliceChart, IReadOnlyList<SliceBar>?>(nameof(Slices));

    public static readonly StyledProperty<double> AverageProperty =
        AvaloniaProperty.Register<SliceChart, double>(nameof(Average));

    public static readonly StyledProperty<bool> ShowAverageProperty =
        AvaloniaProperty.Register<SliceChart, bool>(nameof(ShowAverage));

    /// <summary>The share of the height the tallest bar may take, so the average's label has room above it.</summary>
    public static readonly StyledProperty<double> PlotShareProperty =
        AvaloniaProperty.Register<SliceChart, double>(nameof(PlotShare), 120.0 / 140.0);

    private int _hovered = -1;

    static SliceChart()
    {
        AffectsRender<SliceChart>(SlicesProperty, AverageProperty, ShowAverageProperty, PlotShareProperty);
        SlicesProperty.Changed.AddClassHandler<SliceChart>((chart, e) => chart.Follow(e.OldValue, e.NewValue));
    }

    public IReadOnlyList<SliceBar>? Slices
    {
        get => GetValue(SlicesProperty);
        set => SetValue(SlicesProperty, value);
    }

    /// <summary>The average's height, as a fraction like the bars'.</summary>
    public double Average
    {
        get => GetValue(AverageProperty);
        set => SetValue(AverageProperty, value);
    }

    public bool ShowAverage
    {
        get => GetValue(ShowAverageProperty);
        set => SetValue(ShowAverageProperty, value);
    }

    public double PlotShare
    {
        get => GetValue(PlotShareProperty);
        set => SetValue(PlotShareProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var (width, height) = (Bounds.Width, Bounds.Height);
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Slices is not { Count: > 0 } slices || width <= 0)
        {
            return;
        }

        var plot = height * PlotShare;
        var slot = width / slices.Count;
        var bar = Math.Min(MaxBarWidth, slot - 4);
        var ordinary = Colour("Accent");
        var oneOff = Colour("Expense");

        if (_hovered >= 0 && _hovered < slices.Count)
        {
            context.DrawRectangle(Colour("AccentWash"), null, new Rect(_hovered * slot, 0, slot, height), 3, 3);
        }

        for (var i = 0; i < slices.Count; i++)
        {
            var slice = slices[i];
            var left = i * slot + (slot - bar) / 2;
            var everyday = slice.Ordinary * plot;
            var extra = slice.OneOff * plot;

            if (everyday > 0)
            {
                context.DrawRectangle(ordinary, null, new RoundedRect(new Rect(left, height - everyday, bar, everyday), new CornerRadius(3, 3, 0, 0)));
            }

            if (extra > 0)
            {
                using (context.PushOpacity(slice.OneOffCounted ? 1 : 0.35))
                {
                    context.DrawRectangle(oneOff, null, new RoundedRect(new Rect(left, height - everyday - 2 - extra, bar, extra), new CornerRadius(3, 3, 0, 0)));
                }
            }
        }

        if (ShowAverage)
        {
            var y = Math.Round(height - Average * plot) + 0.5;
            using (context.PushOpacity(0.55))
            {
                context.DrawLine(new Pen(Colour("Ink"), 1, new DashStyle([4, 3], 0)), new Point(0, y), new Point(width, y));
            }
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var index = Slices is { Count: > 0 } slices && Bounds.Width > 0 ? (int)(e.GetPosition(this).X / (Bounds.Width / slices.Count)) : -1;
        if (Slices is null || index >= Slices.Count)
        {
            index = -1;
        }

        if (index != _hovered)
        {
            _hovered = index;
            InvalidateVisual();
            ToolTip.SetTip(this, index < 0 ? null : Slices![index].ToolTip);
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hovered = -1;
        ToolTip.SetTip(this, null);
        InvalidateVisual();
    }
}

/// <summary>A thin bar filled to a fraction in a category's colour, over a track in the line colour.</summary>
public sealed class FillBar : ThemedChart
{
    public static readonly StyledProperty<double> FilledProperty =
        AvaloniaProperty.Register<FillBar, double>(nameof(Filled));

    public static readonly StyledProperty<string?> ColorProperty =
        AvaloniaProperty.Register<FillBar, string?>(nameof(Color));

    static FillBar() => AffectsRender<FillBar>(FilledProperty, ColorProperty);

    /// <summary>How full, from 0 to 1.</summary>
    public double Filled
    {
        get => GetValue(FilledProperty);
        set => SetValue(FilledProperty, value);
    }

    /// <summary>The fill's colour, as stored ("#3B82F6").</summary>
    public string? Color
    {
        get => GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        var radius = size.Height / 2;
        context.DrawRectangle(Colour("Line"), null, new Rect(size), radius, radius);
        var filled = Math.Clamp(Filled, 0, 1) * size.Width;
        if (filled > 0)
        {
            context.DrawRectangle(ColorBrushConverter.For(Color), null, new Rect(0, 0, filled, size.Height), radius, radius);
        }
    }
}

/// <summary>
/// The Emergency fund's "what you have saved": one part per month of coverage, each filled as far
/// as the guess at what is saved reaches (<see cref="CoverageMonth.Filled"/>), in the accent over a
/// track in the line colour. The page writes the share and what is to go beside it, so the bar
/// never says anything alone. One drawn element for all the parts, however many months.
/// </summary>
public sealed class CoverageBar : ThemedChart
{
    private const double Gap = 3;

    public static readonly StyledProperty<IReadOnlyList<CoverageMonth>?> MonthsProperty =
        AvaloniaProperty.Register<CoverageBar, IReadOnlyList<CoverageMonth>?>(nameof(Months));

    static CoverageBar()
    {
        AffectsRender<CoverageBar>(MonthsProperty);
        MonthsProperty.Changed.AddClassHandler<CoverageBar>((bar, e) => bar.Follow(e.OldValue, e.NewValue));
    }

    public IReadOnlyList<CoverageMonth>? Months
    {
        get => GetValue(MonthsProperty);
        set => SetValue(MonthsProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Months is not { Count: > 0 } months || Bounds.Width <= 0)
        {
            return;
        }

        var height = Bounds.Height;
        var part = Math.Max((Bounds.Width - Gap * (months.Count - 1)) / months.Count, 1);
        var radius = Math.Min(3, height / 2);
        var track = Colour("Line");
        var fill = Colour("Accent");

        for (var i = 0; i < months.Count; i++)
        {
            var left = i * (part + Gap);
            context.DrawRectangle(track, null, new Rect(left, 0, part, height), radius, radius);
            var filled = Math.Clamp(months[i].Filled, 0, 1) * part;
            if (filled > 0)
            {
                context.DrawRectangle(fill, null, new Rect(left, 0, filled, height), radius, radius);
            }
        }
    }
}
