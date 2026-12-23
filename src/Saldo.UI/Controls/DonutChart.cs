using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Saldo.Presentation.Charts;
using Saldo.UI.Converters;

namespace Saldo.UI.Controls;

/// <summary>
/// A ring of slices, drawn by hand rather than built from elements. The slice under the pointer
/// lifts outwards and names itself in a tooltip. Slices are separated by a thin gap in the card's
/// own colour (<see cref="GapBrush"/>), so neighbouring colours never touch.
/// </summary>
public sealed class DonutChart : Control
{
    private const double HoverLift = 5;
    private const double HoleRatio = 0.6;
    private const double Gap = 2;

    public static readonly StyledProperty<IReadOnlyList<DonutSlice>?> SlicesProperty =
        AvaloniaProperty.Register<DonutChart, IReadOnlyList<DonutSlice>?>(nameof(Slices));

    public static readonly StyledProperty<IBrush?> GapBrushProperty =
        AvaloniaProperty.Register<DonutChart, IBrush?>(nameof(GapBrush), Brushes.White);

    private int _hovered = -1;

    static DonutChart()
    {
        AffectsRender<DonutChart>(SlicesProperty, GapBrushProperty);
        SlicesProperty.Changed.AddClassHandler<DonutChart>((chart, _) =>
        {
            chart._hovered = -1;
            ToolTip.SetTip(chart, null);
        });
    }

    public IReadOnlyList<DonutSlice>? Slices
    {
        get => GetValue(SlicesProperty);
        set => SetValue(SlicesProperty, value);
    }

    public IBrush? GapBrush
    {
        get => GetValue(GapBrushProperty);
        set => SetValue(GapBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        var center = new Point(size.Width / 2, size.Height / 2);
        var outer = Math.Min(size.Width, size.Height) / 2 - HoverLift;
        if (outer <= 0 || Slices is not { Count: > 0 } slices)
        {
            return;
        }

        // A transparent disc so the whole ring area receives the pointer.
        context.DrawEllipse(Brushes.Transparent, null, center, outer + HoverLift, outer + HoverLift);
        var inner = outer * HoleRatio;
        var gapPen = new Pen(GapBrush, Gap);

        if (slices.Count == 1)
        {
            var ring = new CombinedGeometry(
                GeometryCombineMode.Exclude,
                new EllipseGeometry(new Rect(center.X - outer, center.Y - outer, outer * 2, outer * 2)),
                new EllipseGeometry(new Rect(center.X - inner, center.Y - inner, inner * 2, inner * 2)));
            context.DrawGeometry(ColorBrushConverter.For(slices[0].Color), null, ring);
            return;
        }

        var start = 0.0;
        for (var i = 0; i < slices.Count; i++)
        {
            var sweep = slices[i].Share * 360;
            var lift = i == _hovered ? HoverLift : 0;
            context.DrawGeometry(ColorBrushConverter.For(slices[i].Color), gapPen, Segment(center, inner, outer + lift, start, sweep));
            start += sweep;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var index = SliceAt(e.GetPosition(this));
        if (index == _hovered)
        {
            return;
        }

        _hovered = index;
        InvalidateVisual();
        ToolTip.SetTip(this, index < 0 ? null : Slices![index].ToolTip);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hovered = -1;
        ToolTip.SetTip(this, null);
        InvalidateVisual();
    }

    private int SliceAt(Point point)
    {
        if (Slices is not { Count: > 0 } slices)
        {
            return -1;
        }

        var dx = point.X - Bounds.Width / 2;
        var dy = point.Y - Bounds.Height / 2;
        var distance = Math.Sqrt(dx * dx + dy * dy);
        var outer = Math.Min(Bounds.Width, Bounds.Height) / 2;
        if (distance > outer || distance < (outer - HoverLift) * HoleRatio)
        {
            return -1;
        }

        // Angle clockwise from twelve o'clock, matching how the slices are laid out.
        var angle = Math.Atan2(dx, -dy) * 180 / Math.PI;
        if (angle < 0)
        {
            angle += 360;
        }

        var start = 0.0;
        for (var i = 0; i < slices.Count; i++)
        {
            start += slices[i].Share * 360;
            if (angle < start)
            {
                return i;
            }
        }

        return slices.Count - 1;
    }

    private static Geometry Segment(Point center, double inner, double outer, double startDegrees, double sweepDegrees)
    {
        var a0 = startDegrees * Math.PI / 180;
        var a1 = (startDegrees + sweepDegrees) * Math.PI / 180;
        var large = sweepDegrees > 180;

        Point On(double radius, double angle) =>
            new(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle));

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(On(outer, a0), true);
            g.ArcTo(On(outer, a1), new Size(outer, outer), 0, large, SweepDirection.Clockwise);
            g.LineTo(On(inner, a1));
            g.ArcTo(On(inner, a0), new Size(inner, inner), 0, large, SweepDirection.CounterClockwise);
            g.EndFigure(true);
        }

        return geometry;
    }
}
