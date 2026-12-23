using Avalonia;
using Avalonia.Media;
using Saldo.Presentation.Charts;
using Saldo.Presentation.Localization;
using Saldo.UI.Formatting;

namespace Saldo.UI.Controls;

/// <summary>
/// What is owed over time, falling: the history from balance updates and repayments as a filled
/// line, then from today the estimates — at the current repayment (dashed), and paying more
/// (dotted, in the accent) — each ending in a dot on its payoff month. Built on
/// <see cref="TimeChart"/> like Investments' chart. Every line is named in the page's legend and
/// differs by dash, so colour never carries meaning alone.
/// </summary>
public sealed class DebtChart : TimeChart
{
    public static readonly StyledProperty<DebtChartData> DataProperty =
        AvaloniaProperty.Register<DebtChart, DebtChartData>(nameof(Data), DebtChartData.Empty);

    static DebtChart() => AffectsRender<DebtChart>(DataProperty);

    public DebtChartData Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));

        var data = Data ?? DebtChartData.Empty;
        var all = data.History.Concat(data.Lines.SelectMany(l => l.Points)).ToList();
        if (all.Count < 1)
        {
            return;
        }

        // The scale first: its labels decide how far in the plot starts.
        var (step, top) = Scale((double)all.Max(p => p.Owed));
        var width = Bounds.Width - Left - Right;
        var height = Bounds.Height - Top - Bottom;
        if (width <= 20 || height <= 20)
        {
            return;
        }

        var minDay = all.Min(p => p.Date.DayNumber);
        var maxDay = Math.Max(all.Max(p => p.Date.DayNumber), minDay + 1);

        double X(DateOnly d) => Left + (d.DayNumber - minDay) / (double)(maxDay - minDay) * width;
        double Y(decimal v) => Top + height - (double)v / top * height;

        // What is still owed is money still to pay out: the expense colour, never the income one.
        var owed = Colour("Expense");
        var accent = Colour("Accent");
        var surface = Colour("Surface");

        DrawAxes(dc, minDay, maxDay, step, top, X, Y, width, height);

        if (data.History.Count > 0)
        {
            var points = data.History.Select(p => new Point(X(p.Date), Y(p.Owed))).ToList();
            if (points.Count == 1)
            {
                // A debt added today: one point, drawn as a dot rather than a line of no length.
                dc.DrawEllipse(owed, null, points[0], 4.5, 4.5);
            }
            else
            {
                using (dc.PushOpacity(0.14))
                {
                    dc.DrawGeometry(owed, null, Area(points, Y(0)));
                }

                dc.DrawGeometry(null, Pen(owed, 2.25), Polyline(points));
            }
        }

        foreach (var line in data.Lines)
        {
            var brush = line.IsAlternative ? accent : owed;
            dc.DrawGeometry(null, Pen(brush, line.IsAlternative ? 2.25 : 2, line.Dashes), Polyline(line.Points.Select(p => new Point(X(p.Date), Y(p.Owed)))));

            // Its payoff month, marked where the line meets nothing owed.
            var end = line.Points[^1];
            dc.DrawEllipse(surface, new Pen(brush, 2), new Point(X(end.Date), Y(end.Owed)), 4, 4);
        }

        if (data.Lines.Count > 0)
        {
            DrawToday(dc, X(data.Lines[0].Points[0].Date), height);
        }

        if (HoverX is { } hx && hx >= Left && hx <= Left + width)
        {
            DrawHover(dc, hx, X, Y, owed, accent, Top + height);
        }
    }

    private void DrawHover(DrawingContext dc, double hx, Func<DateOnly, double> x, Func<decimal, double> y, IBrush owed, IBrush accent, double baseline)
    {
        var data = Data;
        var format = UiFormat.Current;
        var surface = Colour("Surface");
        var rows = new List<(string Label, decimal Value, IBrush Dot)>();
        DateOnly date;
        var future = data.Lines.Count > 0 && hx >= x(data.Lines[0].Points[0].Date);
        if (future)
        {
            // The longest line sets the months; a line already paid off by then reads nothing owed.
            var longest = data.Lines.MaxBy(l => l.Points.Count)!.Points;
            var index = Nearest(longest, p => p.Date, hx, x);
            date = longest[index].Date;
            foreach (var line in data.Lines)
            {
                var value = index < line.Points.Count ? line.Points[index].Owed : 0m;
                var brush = line.IsAlternative ? accent : owed;
                rows.Add((line.Name, value, brush));
                dc.DrawEllipse(surface, new Pen(brush, 2), new Point(x(date), y(value)), 3.5, 3.5);
            }
        }
        else if (data.History.Count > 0)
        {
            var p = data.History[Nearest(data.History, p => p.Date, hx, x)];
            date = p.Date;
            rows.Add((Loc.T("Owed"), p.Owed, owed));
            dc.DrawEllipse(surface, new Pen(owed, 2), new Point(x(date), y(p.Owed)), 4, 4);
        }
        else
        {
            return;
        }

        DrawReadout(dc, x(date), baseline, future ? format.FormatMonth(date) : format.FormatDate(date), rows);
    }
}
