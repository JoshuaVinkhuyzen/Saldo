using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Saldo.Presentation.Localization;
using Saldo.UI.Formatting;

namespace Saldo.UI.Controls;

/// <summary>
/// What the charts of money over time share — Investments' <see cref="GrowthChart"/> and Debt's
/// <see cref="DebtChart"/>: the margins, a round value axis, a year axis, today's marker, the
/// hover readout, and the drawing helpers. Each chart draws its own lines on top.
/// </summary>
public abstract class TimeChart : ThemedChart
{
    private const double MinLeft = 64;
    protected const double Right = 14;
    protected const double Top = 22;
    protected const double Bottom = 26;

    /// <summary>
    /// The plot's left edge: wide enough for the value axis's widest label, which carries the
    /// currency ("€ 250.000"). Set by <see cref="Scale"/>, before anything is placed.
    /// </summary>
    protected double Left { get; private set; } = MinLeft;

    /// <summary>Where the pointer is over the chart, or null when it is elsewhere.</summary>
    protected double? HoverX { get; private set; }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        HoverX = e.GetPosition(this).X;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        HoverX = null;
        InvalidateVisual();
    }

    /// <summary>The value gridlines and their labels, and a tick and label for each year (every fifth over a long span).</summary>
    protected void DrawAxes(DrawingContext dc, int minDay, int maxDay, double step, double top, Func<DateOnly, double> x, Func<decimal, double> y, double width, double height)
    {
        var ink = Colour("InkMuted");
        var gridPen = new Pen(Colour("LineStrong"), 1);
        for (var v = 0.0; v <= top + step / 2; v += step)
        {
            var at = y((decimal)v);
            dc.DrawLine(gridPen, new Point(Left, at), new Point(Left + width, at));
            var label = Text(AxisLabel(v), 10, ink);
            dc.DrawText(label, new Point(Left - 8 - label.Width, at - label.Height / 2));
        }

        var firstYear = DateOnly.FromDayNumber(minDay).Year + 1;
        var lastYear = DateOnly.FromDayNumber(maxDay).Year;
        var every = lastYear - firstYear > 14 ? 5 : lastYear - firstYear > 7 ? 2 : 1;
        for (var year = firstYear; year <= lastYear; year++)
        {
            if (year % every != 0)
            {
                continue;
            }

            var at = x(new DateOnly(year, 1, 1));
            dc.DrawLine(gridPen, new Point(at, Top + height), new Point(at, Top + height + 4));
            var label = Text(year.ToString(CultureInfo.InvariantCulture), 10, ink);
            dc.DrawText(label, new Point(at - label.Width / 2, Top + height + 7));
        }
    }

    /// <summary>A dashed line where the past ends and the estimates begin, with "Today" over it.</summary>
    protected void DrawToday(DrawingContext dc, double at, double height)
    {
        dc.DrawLine(Pen(Colour("InkFaint"), 1, [3, 3]), new Point(at, Top - 6), new Point(at, Top + height));
        var today = Text(Loc.T("Today"), 10, Colour("InkMuted"));
        dc.DrawText(today, new Point(at - today.Width / 2, Top - 20));
    }

    /// <summary>
    /// The hover readout at <paramref name="cx"/>: a dashed guide, then a card with the date and one
    /// row per line — a dot in its colour, its name and its amount — kept inside the plot.
    /// </summary>
    protected void DrawReadout(DrawingContext dc, double cx, double baseline, string title, IReadOnlyList<(string Label, decimal Value, IBrush Dot)> rows)
    {
        var ink = Colour("InkMuted");
        var surface = Colour("Surface");
        dc.DrawLine(Pen(Colour("InkFaint"), 1, [2, 2]), new Point(cx, Top), new Point(cx, baseline));

        var heading = Text(title, 11, ink, FontWeight.SemiBold);
        var labels = rows.Select(r => Text(r.Label, 11, ink)).ToList();
        var values = rows.Select(r => Text(UiFormat.Current.FormatMoney(r.Value), 11, Colour("Ink"), FontWeight.SemiBold)).ToList();
        var boxWidth = Math.Max(heading.Width, labels.Max(l => l.Width) + 16 + values.Max(v => v.Width) + 14) + 20;
        var boxHeight = 12 + heading.Height + 4 + rows.Count * 17 + 6;
        var bx = cx + 12 + boxWidth > Bounds.Width - Right ? cx - 12 - boxWidth : cx + 12;
        var box = new Rect(Math.Max(bx, 0), Top, boxWidth, boxHeight);
        dc.DrawRectangle(surface, new Pen(Colour("LineStrong"), 1), box, 8, 8);
        dc.DrawText(heading, new Point(box.X + 10, box.Y + 8));
        for (var i = 0; i < rows.Count; i++)
        {
            var rowY = box.Y + 8 + heading.Height + 4 + i * 17;
            dc.DrawEllipse(rows[i].Dot, null, new Point(box.X + 14, rowY + labels[i].Height / 2), 3.5, 3.5);
            dc.DrawText(labels[i], new Point(box.X + 24, rowY));
            dc.DrawText(values[i], new Point(box.Right - 10 - values[i].Width, rowY));
        }
    }

    /// <summary>The index of the point nearest <paramref name="hx"/> across.</summary>
    protected static int Nearest<T>(IReadOnlyList<T> points, Func<T, DateOnly> date, double hx, Func<DateOnly, double> x)
    {
        var best = 0;
        for (var i = 1; i < points.Count; i++)
        {
            if (Math.Abs(x(date(points[i])) - hx) < Math.Abs(x(date(points[best])) - hx))
            {
                best = i;
            }
        }

        return best;
    }

    /// <summary>An amount on the value axis: whole money, with the symbol where the user puts it.</summary>
    private static string AxisLabel(double value) => UiFormat.Current.FormatWholeMoney((decimal)value);

    /// <summary>
    /// The value axis for a largest value of <paramref name="max"/>: its step and top (see
    /// <see cref="NiceScale"/>), and <see cref="Left"/> made wide enough for its labels.
    /// </summary>
    protected (double Step, double Top) Scale(double max)
    {
        var (step, top) = NiceScale(max);
        var ink = Colour("InkMuted");
        var widest = 0.0;
        for (var v = 0.0; v <= top + step / 2; v += step)
        {
            widest = Math.Max(widest, Text(AxisLabel(v), 10, ink).Width);
        }

        Left = Math.Max(MinLeft, Math.Ceiling(widest) + 8 + 6);
        return (step, top);
    }

    /// <summary>A round step (1, 2, 2.5 or 5 × 10ⁿ) giving about four gridlines, and the top it reaches.</summary>
    protected static (double Step, double Top) NiceScale(double max)
    {
        if (max <= 0)
        {
            return (1, 4);
        }

        var raw = max / 4;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var step = new[] { 1, 2, 2.5, 5, 10 }.Select(m => m * magnitude).First(s => s >= raw);
        return (step, Math.Ceiling(max * 1.04 / step) * step);
    }

    protected static StreamGeometry Polyline(IEnumerable<Point> points)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        var first = true;
        foreach (var point in points)
        {
            if (first)
            {
                context.BeginFigure(point, false);
                first = false;
            }
            else
            {
                context.LineTo(point);
            }
        }

        if (!first)
        {
            context.EndFigure(false);
        }

        return geometry;
    }

    protected static StreamGeometry Area(IReadOnlyList<Point> points, double baseline)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        context.BeginFigure(new Point(points[0].X, baseline), true);
        foreach (var point in points)
        {
            context.LineTo(point);
        }

        context.LineTo(new Point(points[^1].X, baseline));
        context.EndFigure(true);
        return geometry;
    }

    protected static StreamGeometry Band(IReadOnlyList<Point> upper, IReadOnlyList<Point> lower)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        context.BeginFigure(upper[0], true);
        foreach (var point in upper.Skip(1))
        {
            context.LineTo(point);
        }

        foreach (var point in lower.Reverse())
        {
            context.LineTo(point);
        }

        context.EndFigure(true);
        return geometry;
    }

    protected static Pen Pen(IBrush brush, double thickness, IReadOnlyList<double>? dashes = null) =>
        new(brush, thickness, dashes is null ? null : new DashStyle(dashes, 0), lineJoin: PenLineJoin.Round);

    protected FormattedText Text(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal)
    {
        var family = this.TryFindResource("UiFont", out var found) && found is FontFamily f ? f : FontFamily.Default;
        return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(family, FontStyle.Normal, weight), size, brush);
    }
}
