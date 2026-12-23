using Avalonia;
using Avalonia.Media;
using Saldo.Core.Dtos;
using Saldo.Presentation.Charts;
using Saldo.Presentation.Localization;
using Saldo.UI.Formatting;

namespace Saldo.UI.Controls;

/// <summary>
/// Paid in against what it is worth, over time, then three futures fanning out from today:
/// conservative, expected and aggressive. Hand-drawn like the other charts. The gap between paid
/// in and worth is the gain, shaded; the futures share one band between the lowest and highest.
/// Hovering shows the figures on that date. Every line is named in the page's legend, and the
/// scenarios differ by dash as well as weight, so colour never carries identity alone.
/// </summary>
public sealed class GrowthChart : TimeChart
{
    public static readonly StyledProperty<GrowthChartData> DataProperty =
        AvaloniaProperty.Register<GrowthChart, GrowthChartData>(nameof(Data), GrowthChartData.Empty);

    static GrowthChart() => AffectsRender<GrowthChart>(DataProperty);

    public GrowthChartData Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public override void Render(DrawingContext dc)
    {
        // Transparent, so the whole plot takes the pointer.
        dc.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));

        var data = Data ?? GrowthChartData.Empty;
        var all = data.History.Concat(data.Scenarios.SelectMany(s => s.Points)).ToList();
        if (all.Count < 2)
        {
            return;
        }

        // The scale first: its labels decide how far in the plot starts.
        var (step, top) = Scale((double)all.Max(p => Math.Max(p.Value, p.PaidIn)));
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

        var accent = Colour("Accent");
        var saving = Colour("Saving");

        DrawAxes(dc, minDay, maxDay, step, top, X, Y, width, height);

        // The past: paid in as a filled area, the gain shaded above it, worth as the main line.
        if (data.History.Count > 0)
        {
            var h = data.History;
            using (dc.PushOpacity(0.35))
            {
                dc.DrawGeometry(saving, null, Area(h.Select(p => new Point(X(p.Date), Y(p.PaidIn))).ToList(), Y(0)));
            }

            using (dc.PushOpacity(0.12))
            {
                dc.DrawGeometry(accent, null, Band(
                    h.Select(p => new Point(X(p.Date), Y(p.Value))).ToList(),
                    h.Select(p => new Point(X(p.Date), Y(p.PaidIn))).ToList()));
            }

            dc.DrawGeometry(null, Pen(saving, 1.5), Polyline(h.Select(p => new Point(X(p.Date), Y(p.PaidIn)))));
            dc.DrawGeometry(null, Pen(accent, 2.25), Polyline(h.Select(p => new Point(X(p.Date), Y(p.Value)))));
        }

        // The futures: a band between the lowest and highest, paid in dashed, the three lines.
        if (data.Scenarios.Count > 0)
        {
            var low = data.Scenarios[0].Points;
            var high = data.Scenarios[^1].Points;
            using (dc.PushOpacity(0.08))
            {
                dc.DrawGeometry(accent, null, Band(
                    high.Select(p => new Point(X(p.Date), Y(p.Value))).ToList(),
                    low.Select(p => new Point(X(p.Date), Y(p.Value))).ToList()));
            }

            dc.DrawGeometry(null, Pen(saving, 1.5, [4, 3]), Polyline(low.Select(p => new Point(X(p.Date), Y(p.PaidIn)))));
            foreach (var scenario in data.Scenarios)
            {
                dc.DrawGeometry(null, Pen(accent, scenario.Thickness, scenario.Dashes), Polyline(scenario.Points.Select(p => new Point(X(p.Date), Y(p.Value)))));
            }

            // Where the past ends and the estimates begin.
            DrawToday(dc, X(low[0].Date), height);
        }

        if (HoverX is { } hx && hx >= Left && hx <= Left + width)
        {
            DrawHover(dc, hx, X, Y, accent, saving, Top + height);
        }
    }

    private void DrawHover(DrawingContext dc, double hx, Func<DateOnly, double> x, Func<decimal, double> y, IBrush accent, IBrush saving, double baseline)
    {
        var data = Data;
        var format = UiFormat.Current;
        var surface = Colour("Surface");
        var rows = new List<(string Label, decimal Value, IBrush Dot)>();
        DateOnly date;
        var future = data.Scenarios.Count > 0 && hx >= x(data.Scenarios[0].Points[0].Date);
        if (future)
        {
            var points = data.Scenarios[0].Points;
            var index = Nearest(points, p => p.Date, hx, x);
            date = points[index].Date;
            foreach (var scenario in data.Scenarios.Reverse())
            {
                rows.Add((scenario.Name, scenario.Points[index].Value, accent));
                dc.DrawEllipse(surface, new Pen(accent, 2), new Point(x(date), y(scenario.Points[index].Value)), 3.5, 3.5);
            }

            rows.Add((Loc.T("Paid in"), points[index].PaidIn, saving));
        }
        else if (data.History.Count > 0)
        {
            var index = Nearest(data.History, p => p.Date, hx, x);
            var p = data.History[index];
            date = p.Date;
            rows.Add((Loc.T("Worth"), p.Value, accent));
            rows.Add((Loc.T("Paid in"), p.PaidIn, saving));
            rows.Add((Loc.T("Gained"), p.Value - p.PaidIn, Colour("InkFaint")));
            dc.DrawEllipse(surface, new Pen(accent, 2), new Point(x(date), y(p.Value)), 4, 4);
            dc.DrawEllipse(surface, new Pen(saving, 2), new Point(x(date), y(p.PaidIn)), 3.5, 3.5);
        }
        else
        {
            return;
        }

        DrawReadout(dc, x(date), baseline, future ? format.FormatMonth(date) : format.FormatDate(date), rows);
    }
}
