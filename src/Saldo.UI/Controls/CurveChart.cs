using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Saldo.Presentation.ViewModels;

namespace Saldo.UI.Controls;

/// <summary>
/// The Ledger's running total: one line, drawn by hand, over a dashed zero line. Its points come
/// from the view model as fractions of the plot (<see cref="CurvePoint"/>), so the plot can be any
/// size.
/// </summary>
public sealed class CurveChart : Control
{
    /// <summary>Room at the top and bottom, so the line's caps and a balance check's marker are not cut off.</summary>
    public const double Inset = 6;

    public static readonly StyledProperty<IReadOnlyList<CurvePoint>?> PointsProperty =
        AvaloniaProperty.Register<CurveChart, IReadOnlyList<CurvePoint>?>(nameof(Points));

    public static readonly StyledProperty<double> ZeroLineProperty =
        AvaloniaProperty.Register<CurveChart, double>(nameof(ZeroLine), 1);

    public static readonly StyledProperty<IBrush?> LineBrushProperty =
        AvaloniaProperty.Register<CurveChart, IBrush?>(nameof(LineBrush));

    public static readonly StyledProperty<IBrush?> ZeroBrushProperty =
        AvaloniaProperty.Register<CurveChart, IBrush?>(nameof(ZeroBrush));

    public static readonly StyledProperty<IBrush?> MarkerFillProperty =
        AvaloniaProperty.Register<CurveChart, IBrush?>(nameof(MarkerFill));

    static CurveChart()
    {
        AffectsRender<CurveChart>(PointsProperty, ZeroLineProperty, LineBrushProperty, ZeroBrushProperty, MarkerFillProperty);
    }

    public IReadOnlyList<CurvePoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    /// <summary>Where zero is, as a fraction of the plot's height from the top.</summary>
    public double ZeroLine
    {
        get => GetValue(ZeroLineProperty);
        set => SetValue(ZeroLineProperty, value);
    }

    public IBrush? LineBrush
    {
        get => GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    public IBrush? ZeroBrush
    {
        get => GetValue(ZeroBrushProperty);
        set => SetValue(ZeroBrushProperty, value);
    }

    /// <summary>The inside of a balance check's marker: a ring in the line's colour, so the shape tells it, not a colour.</summary>
    public IBrush? MarkerFill
    {
        get => GetValue(MarkerFillProperty);
        set => SetValue(MarkerFillProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var (width, height) = (Bounds.Width, Bounds.Height);
        if (Points is not { Count: > 0 } points || width <= 0 || height <= 0)
        {
            return;
        }

        double Y(double fraction) => Inset + fraction * Math.Max(height - 2 * Inset, 0);

        // A fitted scale (0.6.0) may leave zero off the plot: then there is no zero line to draw.
        if (ZeroBrush is { } zero && ZeroLine is >= 0 and <= 1)
        {
            var y = Math.Round(Y(ZeroLine)) + 0.5;
            context.DrawLine(new Pen(zero, 1, new DashStyle([4, 3], 0)), new Point(0, y), new Point(width, y));
        }

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(new Point(points[0].X * width, Y(points[0].Y)), false);
            for (var i = 1; i < points.Count; i++)
            {
                g.LineTo(new Point(points[i].X * width, Y(points[i].Y)));
            }

            g.EndFigure(false);
        }

        context.DrawGeometry(null, new Pen(LineBrush, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);

        // A balance check: a small diamond where the line lands on the check, after its jump.
        var marker = new Pen(LineBrush, 2);
        foreach (var point in points)
        {
            if (point.Check is null)
            {
                continue;
            }

            var (x, y) = (point.X * width, Y(point.Y));
            var diamond = new StreamGeometry();
            using (var g = diamond.Open())
            {
                g.BeginFigure(new Point(x, y - 5), true);
                g.LineTo(new Point(x + 5, y));
                g.LineTo(new Point(x, y + 5));
                g.LineTo(new Point(x - 5, y));
                g.EndFigure(true);
            }

            context.DrawGeometry(MarkerFill, marker, diamond);
        }
    }
}
