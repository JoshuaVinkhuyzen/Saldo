using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Saldo.Presentation.ViewModels;

namespace Saldo.UI.Controls;

/// <summary>
/// Bars above and below a zero line, drawn by hand like the other charts: one element for the
/// whole chart, whatever the number of bars. A tree of elements per bar was five thousand
/// elements for a year of weeks in WPF. What a bar is — how far it reaches up or down, where the
/// zero line sits — comes from the view model as fractions of the plot (<see cref="SignedBar"/>);
/// the sizes and colours are set where the chart is used.
/// </summary>
public sealed class BarChart : Control
{
    private const double LabelGap = 6;
    private const double LabelFontSize = 10;
    private const double SlotGap = 2;
    private const double AxisGap = 8;

    public static readonly StyledProperty<IReadOnlyList<SignedBar>?> BarsProperty =
        AvaloniaProperty.Register<BarChart, IReadOnlyList<SignedBar>?>(nameof(Bars));

    public static readonly StyledProperty<double> PlotHeightProperty =
        AvaloniaProperty.Register<BarChart, double>(nameof(PlotHeight), 150);

    public static readonly StyledProperty<double> MaxBarWidthProperty =
        AvaloniaProperty.Register<BarChart, double>(nameof(MaxBarWidth), 36);

    public static readonly StyledProperty<double> BarRadiusProperty =
        AvaloniaProperty.Register<BarChart, double>(nameof(BarRadius), 3);

    public static readonly StyledProperty<bool> ShowLabelsProperty =
        AvaloniaProperty.Register<BarChart, bool>(nameof(ShowLabels));

    public static readonly StyledProperty<IBrush?> UpBrushProperty = AvaloniaProperty.Register<BarChart, IBrush?>(nameof(UpBrush));

    public static readonly StyledProperty<IBrush?> DownBrushProperty = AvaloniaProperty.Register<BarChart, IBrush?>(nameof(DownBrush));

    public static readonly StyledProperty<IBrush?> LineBrushProperty = AvaloniaProperty.Register<BarChart, IBrush?>(nameof(LineBrush));

    public static readonly StyledProperty<IBrush?> LabelBrushProperty = AvaloniaProperty.Register<BarChart, IBrush?>(nameof(LabelBrush));

    public static readonly StyledProperty<IBrush?> HoverBrushProperty = AvaloniaProperty.Register<BarChart, IBrush?>(nameof(HoverBrush));

    public static readonly StyledProperty<IReadOnlyList<AxisTick>?> TicksProperty =
        AvaloniaProperty.Register<BarChart, IReadOnlyList<AxisTick>?>(nameof(Ticks));

    public static readonly StyledProperty<IBrush?> GridBrushProperty = AvaloniaProperty.Register<BarChart, IBrush?>(nameof(GridBrush));

    private int _hovered = -1;

    static BarChart()
    {
        AffectsRender<BarChart>(BarsProperty, PlotHeightProperty, MaxBarWidthProperty, BarRadiusProperty, ShowLabelsProperty,
            UpBrushProperty, DownBrushProperty, LineBrushProperty, LabelBrushProperty, HoverBrushProperty, TicksProperty, GridBrushProperty);
        AffectsMeasure<BarChart>(BarsProperty, PlotHeightProperty, ShowLabelsProperty);
        BarsProperty.Changed.AddClassHandler<BarChart>((chart, _) => chart.Reset());
    }

    /// <summary>The bars, left to right.</summary>
    public IReadOnlyList<SignedBar>? Bars
    {
        get => GetValue(BarsProperty);
        set => SetValue(BarsProperty, value);
    }

    /// <summary>How tall the plot is; the bars' fractions are of this.</summary>
    public double PlotHeight
    {
        get => GetValue(PlotHeightProperty);
        set => SetValue(PlotHeightProperty, value);
    }

    /// <summary>A bar never grows wider than this, however few there are.</summary>
    public double MaxBarWidth
    {
        get => GetValue(MaxBarWidthProperty);
        set => SetValue(MaxBarWidthProperty, value);
    }

    /// <summary>How round the end of a bar away from the zero line is.</summary>
    public double BarRadius
    {
        get => GetValue(BarRadiusProperty);
        set => SetValue(BarRadiusProperty, value);
    }

    /// <summary>Whether the bars' labels are written under the plot.</summary>
    public bool ShowLabels
    {
        get => GetValue(ShowLabelsProperty);
        set => SetValue(ShowLabelsProperty, value);
    }

    /// <summary>The colour of a bar above the zero line.</summary>
    public IBrush? UpBrush
    {
        get => GetValue(UpBrushProperty);
        set => SetValue(UpBrushProperty, value);
    }

    /// <summary>The colour of a bar below the zero line.</summary>
    public IBrush? DownBrush
    {
        get => GetValue(DownBrushProperty);
        set => SetValue(DownBrushProperty, value);
    }

    public IBrush? LineBrush
    {
        get => GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    public IBrush? LabelBrush
    {
        get => GetValue(LabelBrushProperty);
        set => SetValue(LabelBrushProperty, value);
    }

    /// <summary>A faint wash behind the bar the pointer is on.</summary>
    public IBrush? HoverBrush
    {
        get => GetValue(HoverBrushProperty);
        set => SetValue(HoverBrushProperty, value);
    }

    /// <summary>
    /// The value axis: a gridline and a label (the amount, with its currency) for each tick. Null
    /// or empty draws none. A phone has no hover, so this is how a bar's size is read there.
    /// </summary>
    public IReadOnlyList<AxisTick>? Ticks
    {
        get => GetValue(TicksProperty);
        set => SetValue(TicksProperty, value);
    }

    /// <summary>The colour of the gridlines; the zero line keeps <see cref="LineBrush"/>.</summary>
    public IBrush? GridBrush
    {
        get => GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    /// <summary>The room the axis's labels take on the left: the widest one, and a gap.</summary>
    private double AxisWidth
    {
        get
        {
            if (Ticks is not { Count: > 0 } ticks)
            {
                return 0;
            }

            return Math.Ceiling(ticks.Max(t => AxisText(t.Label).Width)) + AxisGap;
        }
    }

    private FormattedText AxisText(string text)
    {
        var family = this.TryFindResource("UiFont", out var found) && found is FontFamily f ? f : FontFamily.Default;
        return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(family),
            LabelFontSize, LabelBrush ?? Brushes.Gray);
    }

    private double LabelRoom => ShowLabels ? LabelGap + Math.Ceiling(LabelFontSize * 1.4) : 0;

    private void Reset()
    {
        _hovered = -1;
        ToolTip.SetTip(this, null);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = Bars?.Count ?? 0;
        var width = double.IsInfinity(availableSize.Width) ? count * (MaxBarWidth + SlotGap) : availableSize.Width;
        return new Size(width, PlotHeight + LabelRoom);
    }

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var plot = PlotHeight;
        if (width <= 0 || plot <= 0 || Bars is not { Count: > 0 } bars)
        {
            return;
        }

        // The whole area takes the pointer, not just the ink.
        context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, plot + LabelRoom));

        var axis = AxisWidth;
        var slot = (width - axis) / bars.Count;
        var barWidth = Math.Max(1, Math.Min(MaxBarWidth, slot - SlotGap));
        var zero = Math.Round(bars[0].Top * plot);

        DrawAxis(context, axis, width, plot);

        if (_hovered >= 0 && _hovered < bars.Count && HoverBrush is { } hover)
        {
            context.DrawRectangle(hover, null, new Rect(axis + _hovered * slot, 0, slot, plot), 3, 3);
        }

        for (var i = 0; i < bars.Count; i++)
        {
            var bar = bars[i];
            var left = Math.Round(axis + i * slot + (slot - barWidth) / 2);

            // A value too small for a pixel still shows as a hairline: it is not nothing.
            if (bar.Up > 0 && UpBrush is { } up)
            {
                var height = Math.Max(1, bar.Up * plot);
                DrawBar(context, up, new Rect(left, zero - height, barWidth, height), roundTop: true);
            }

            if (bar.Down > 0 && DownBrush is { } down)
            {
                var height = Math.Max(1, bar.Down * plot);
                DrawBar(context, down, new Rect(left, zero, barWidth, height), roundTop: false);
            }
        }

        // The zero line, over the bars' feet.
        if (LineBrush is { } line)
        {
            context.DrawRectangle(line, null, new Rect(axis, zero, width - axis, 1));
        }

        if (ShowLabels)
        {
            DrawLabels(context, bars, axis, slot, plot + LabelGap);
        }
    }

    /// <summary>The gridlines across the plot and, in the gutter on the left, what each one is worth.</summary>
    private void DrawAxis(DrawingContext context, double axis, double width, double plot)
    {
        if (Ticks is not { Count: > 0 } ticks)
        {
            return;
        }

        var grid = GridBrush ?? LineBrush;
        foreach (var tick in ticks)
        {
            var y = Math.Round(Math.Min(tick.Position * plot, plot - 1));
            if (grid is not null)
            {
                context.DrawRectangle(grid, null, new Rect(axis, y, width - axis, 1));
            }

            // The first and last labels sit inside the plot rather than over its edges.
            var text = AxisText(tick.Label);
            var at = Math.Max(0, Math.Min(y + 0.5 - text.Height / 2, plot - text.Height));
            context.DrawText(text, new Point(axis - AxisGap - text.Width, at));
        }
    }

    /// <summary>A bar with its far end rounded and its foot square on the zero line.</summary>
    private void DrawBar(DrawingContext context, IBrush brush, Rect rect, bool roundTop)
    {
        var radius = Math.Min(BarRadius, Math.Min(rect.Height, rect.Width / 2));
        if (radius < 0.5)
        {
            context.DrawRectangle(brush, null, rect);
            return;
        }

        context.DrawRectangle(brush, null, rect, radius, radius);

        // Square off the end that stands on the line.
        var foot = roundTop
            ? new Rect(rect.X, rect.Bottom - radius, rect.Width, radius)
            : new Rect(rect.X, rect.Y, rect.Width, radius);
        context.DrawRectangle(brush, null, foot);
    }

    private void DrawLabels(DrawingContext context, IReadOnlyList<SignedBar> bars, double axis, double slot, double top)
    {
        var family = this.TryFindResource("UiFont", out var found) && found is FontFamily f ? f : FontFamily.Default;
        var typeface = new Typeface(family);
        var brush = LabelBrush ?? Brushes.Gray;

        for (var i = 0; i < bars.Count; i++)
        {
            if (string.IsNullOrEmpty(bars[i].Label))
            {
                continue;
            }

            var text = new FormattedText(bars[i].Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, LabelFontSize, brush);

            // Centred under its bar, but never over the edge of the chart.
            var left = axis + i * slot + (slot - text.Width) / 2;
            left = Math.Max(axis, Math.Min(left, Bounds.Width - text.Width));
            context.DrawText(text, new Point(Math.Round(left), top));
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var index = BarAt(e.GetPosition(this));
        if (index == _hovered)
        {
            return;
        }

        _hovered = index;
        InvalidateVisual();
        ToolTip.SetTip(this, index < 0 ? null : Bars![index].ToolTip);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hovered >= 0)
        {
            InvalidateVisual();
        }

        Reset();
    }

    private int BarAt(Point point)
    {
        if (Bars is not { Count: > 0 } bars || Bounds.Width <= 0 || point.Y < 0 || point.Y > PlotHeight || point.X < 0)
        {
            return -1;
        }

        var axis = AxisWidth;
        if (point.X < axis)
        {
            return -1;
        }

        var index = (int)((point.X - axis) / ((Bounds.Width - axis) / bars.Count));
        return index < bars.Count ? index : -1;
    }
}
