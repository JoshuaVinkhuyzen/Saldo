using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Saldo.UI.Controls;

/// <summary>
/// A finger's sideways swipe scrolls the periods (A-M5, 0.4.0): on a phone the table shows a period
/// or two at a time, and only the scroll bar's small arrows moved it. A swipe that starts more
/// upright than sideways is left to the page, which scrolls up and down as before; one that starts
/// sideways takes the pointer, follows the finger and, let go, glides to a stop.
/// A mouse is not dragged: it has the scroll bar, Shift with the wheel and a touchpad's sideways swipe.
/// </summary>
public sealed partial class PivotTable
{
    // How far a finger moves before the swipe is taken as sideways (or left to the page).
    private const double SwipeStart = 10;

    // The glide after letting go: how much speed is kept each millisecond, and when it stops.
    private const double GlideKeep = 0.996;
    private const double GlideStop = 0.02;

    private readonly List<(ulong Time, double X)> _swipeTrack = [];
    private IPointer? _swipePointer;
    private Point _swipeFrom;
    private double _swipeOffset;
    private bool _swiping;
    private double _glideSpeed;
    private TimeSpan? _glideLast;
    private bool _gliding;

    private void ListenForSwipes()
    {
        AddHandler(PointerPressedEvent, OnSwipePressed, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerMovedEvent, OnSwipeMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnSwipeReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerCaptureLostEvent, (_, _) => EndSwipe(), RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private void OnSwipePressed(object? sender, PointerPressedEventArgs e)
    {
        // A touch anywhere stops a glide, as on any scrolling list.
        _gliding = false;
        if (e.Pointer.Type == PointerType.Mouse || !_scrolls)
        {
            return;
        }

        _swipePointer = e.Pointer;
        _swipeFrom = e.GetPosition(this);
        _swiping = false;
        _swipeTrack.Clear();
    }

    private void OnSwipeMoved(object? sender, PointerEventArgs e)
    {
        if (!ReferenceEquals(e.Pointer, _swipePointer))
        {
            return;
        }

        var point = e.GetPosition(this);
        if (!_swiping)
        {
            var (dx, dy) = (Math.Abs(point.X - _swipeFrom.X), Math.Abs(point.Y - _swipeFrom.Y));
            if (dx < SwipeStart && dy < SwipeStart)
            {
                return;
            }

            if (dy >= dx)
            {
                // More up and down than sideways: the page's scroll.
                _swipePointer = null;
                return;
            }

            _swiping = true;
            _swipeFrom = point;
            _swipeOffset = HorizontalOffset;
            e.Pointer.Capture(this);
        }

        HorizontalOffset = _swipeOffset - (point.X - _swipeFrom.X);
        _swipeTrack.Add((e.Timestamp, point.X));
        if (_swipeTrack.Count > 8)
        {
            _swipeTrack.RemoveAt(0);
        }

        e.Handled = true;
    }

    private void OnSwipeReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!ReferenceEquals(e.Pointer, _swipePointer))
        {
            return;
        }

        var swiping = _swiping;
        var speed = SwipeSpeed(e.Timestamp, e.GetPosition(this).X);
        EndSwipe();
        if (swiping)
        {
            e.Pointer.Capture(null);
            e.Handled = true;
            Glide(speed);
        }
    }

    private void EndSwipe()
    {
        _swipePointer = null;
        _swiping = false;
        _swipeTrack.Clear();
    }

    /// <summary>How fast the finger was moving as it let go, in pixels a millisecond (positive is to the right), over the last tenth of a second.</summary>
    private double SwipeSpeed(ulong time, double x)
    {
        var recent = _swipeTrack.Where(t => time - t.Time <= 100).ToList();
        if (recent.Count == 0)
        {
            return 0;
        }

        var (startTime, startX) = recent[0];
        var span = time - startTime;
        return span == 0 ? 0 : (x - startX) / span;
    }

    /// <summary>Carries on after the finger lets go, slowing down; off with the system's animations.</summary>
    private void Glide(double speed)
    {
        if (!Motion.Enabled || Math.Abs(speed) < GlideStop * 4 || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        _glideSpeed = speed;
        _glideLast = null;
        _gliding = true;
        top.RequestAnimationFrame(GlideFrame);
    }

    private void GlideFrame(TimeSpan now)
    {
        if (!_gliding)
        {
            return;
        }

        var elapsed = _glideLast is { } last ? Math.Min((now - last).TotalMilliseconds, 50) : 16;
        _glideLast = now;
        var before = HorizontalOffset;
        HorizontalOffset -= _glideSpeed * elapsed;
        _glideSpeed *= Math.Pow(GlideKeep, elapsed);

        // It stops when it has slowed down, or at either end.
        if (Math.Abs(_glideSpeed) < GlideStop || HorizontalOffset == before || TopLevel.GetTopLevel(this) is not { } top)
        {
            _gliding = false;
            return;
        }

        top.RequestAnimationFrame(GlideFrame);
    }
}
