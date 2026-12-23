using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Saldo.UI.Controls;

/// <summary>What a finger's drag on a control is for, where the page around it scrolls up and down.</summary>
public enum TouchDragKind
{
    /// <summary>Nothing special: the page may take any drag (the default).</summary>
    None,

    /// <summary>
    /// A drag that starts more sideways than upright belongs to the control, to the end, however
    /// the finger wanders; one that starts upright is the page's scroll. For a chart's readout.
    /// </summary>
    Sideways,

    /// <summary>Every drag that starts on the control belongs to it. For a slider.</summary>
    All,
}

/// <summary>
/// Keeps a sideways drag from becoming the page's scroll on a phone (Joshua, 2026-12-07): the
/// page's <see cref="ScrollViewer"/> took any finger that drifted a few pixels up or down, so the
/// years-ahead slider and a chart's line stopped following it unless the finger moved perfectly
/// level. Set <c>controls:TouchDrag.Kind</c> in a style; a mouse is never affected.
/// <para>
/// How: the page's scroll is a gesture recognizer on the scroll viewer, which sees the finger
/// after the control does. While the direction is undecided the recognizer is held off
/// (<see cref="Pointer.IsGestureRecognitionSkipped"/>); once the finger has moved
/// <see cref="Decide"/> pixels it is either let go to the page (upright) or kept off for the rest
/// of the drag, with the pointer captured by the control (sideways). The flag clears itself when
/// the finger lifts.
/// </para>
/// </summary>
public static class TouchDrag
{
    /// <summary>How far a finger moves before its direction is decided: about Android's touch slop.</summary>
    public const double Decide = 8;

    public static readonly AttachedProperty<TouchDragKind> KindProperty =
        AvaloniaProperty.RegisterAttached<InputElement, TouchDragKind>("Kind", typeof(TouchDrag));

    private static readonly AttachedProperty<Hold?> TrackProperty =
        AvaloniaProperty.RegisterAttached<InputElement, Hold?>("Track", typeof(TouchDrag));

    static TouchDrag()
    {
        KindProperty.Changed.AddClassHandler<InputElement>((element, e) =>
        {
            element.RemoveHandler(InputElement.PointerPressedEvent, OnPressed);
            element.RemoveHandler(InputElement.PointerMovedEvent, OnMoved);
            element.RemoveHandler(InputElement.PointerReleasedEvent, OnEnded);
            element.RemoveHandler(InputElement.PointerCaptureLostEvent, OnEnded);
            element.SetValue(TrackProperty, null);
            if (e.NewValue is TouchDragKind.Sideways or TouchDragKind.All)
            {
                // Tunnelling: before anything inside the control, and before the scroll viewer's
                // recognizer, which listens as the event bubbles back up.
                element.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
                element.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
                element.AddHandler(InputElement.PointerReleasedEvent, OnEnded, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
                element.AddHandler(InputElement.PointerCaptureLostEvent, OnEnded, RoutingStrategies.Bubble, handledEventsToo: true);
            }
        });
    }

    public static TouchDragKind GetKind(InputElement element) => element.GetValue(KindProperty);

    public static void SetKind(InputElement element, TouchDragKind value) => element.SetValue(KindProperty, value);

    /// <summary>Which way a drag that starts more sideways than upright is taken.</summary>
    internal static bool IsSideways(Vector moved) => Math.Abs(moved.X) >= Math.Abs(moved.Y);

    /// <summary>Whether the finger has moved far enough for its direction to be decided.</summary>
    internal static bool HasMovedEnough(Vector moved) => Math.Max(Math.Abs(moved.X), Math.Abs(moved.Y)) >= Decide;

    private static void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not InputElement element || e.Pointer.Type == PointerType.Mouse || e.Pointer is not Pointer pointer)
        {
            return;
        }

        if (GetKind(element) == TouchDragKind.All)
        {
            // The whole drag is the control's: the page's scroll never starts. Keep the finger
            // with the control (a slider's thumb takes it itself; its track does not).
            if (!IsWithin(pointer.Captured, element))
            {
                pointer.Capture(element);
            }

            pointer.IsGestureRecognitionSkipped = true;

            // A slider answers anywhere in its box, not only on its thumb and the thin track
            // either side: a finger a little above or below them moves it to where it is.
            var drives = element is Slider slider && !OnSliderParts(slider, e.Source as Visual);
            element.SetValue(TrackProperty, new Hold(pointer, default, Decided: true, Drives: drives));
            if (drives)
            {
                MoveSlider((Slider)element, e);
            }

            return;
        }

        element.SetValue(TrackProperty, new Hold(pointer, e.GetPosition(element), Decided: false));
    }

    private static void OnMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not InputElement element || element.GetValue(TrackProperty) is not { } track || !ReferenceEquals(track.Pointer, e.Pointer))
        {
            return;
        }

        var pointer = track.Pointer;
        if (track.Drives)
        {
            MoveSlider((Slider)element, e);
        }

        if (track.Decided)
        {
            // Kept off for the rest of the drag, should anything have cleared it.
            pointer.IsGestureRecognitionSkipped = true;
            return;
        }

        var moved = e.GetPosition(element) - track.From;
        if (!HasMovedEnough(moved))
        {
            // Not yet: the page waits too, so a slightly slanted start can't become a scroll.
            pointer.IsGestureRecognitionSkipped = true;
            return;
        }

        if (IsSideways(moved))
        {
            pointer.Capture(element);
            pointer.IsGestureRecognitionSkipped = true;
            element.SetValue(TrackProperty, track with { Decided = true });
        }
        else
        {
            // Upright: the page's scroll, which picks up from where the finger went down.
            pointer.IsGestureRecognitionSkipped = false;
            element.SetValue(TrackProperty, null);
        }
    }

    private static void OnEnded(object? sender, RoutedEventArgs e)
    {
        var pointer = e switch
        {
            PointerEventArgs moved => moved.Pointer,
            PointerCaptureLostEventArgs lost => lost.Pointer,
            _ => null,
        };
        if (sender is not InputElement element || element.GetValue(TrackProperty) is not { } track || !ReferenceEquals(track.Pointer, pointer))
        {
            return;
        }

        // A capture handed to something inside the control (a slider's thumb) is still this drag.
        if (e is PointerCaptureLostEventArgs && IsWithin(track.Pointer.Captured, element))
        {
            return;
        }

        element.SetValue(TrackProperty, null);
    }

    private static bool IsWithin(IInputElement? captured, InputElement element) =>
        captured is Visual visual && (ReferenceEquals(visual, element) || element.IsVisualAncestorOf(visual));

    /// <summary>Whether a press landed on what the slider answers itself: its thumb or the track either side.</summary>
    private static bool OnSliderParts(Slider slider, Visual? source)
    {
        if (source is null || slider.GetVisualDescendants().OfType<Track>().FirstOrDefault() is not { } track)
        {
            return true;
        }

        return new Visual?[] { track.Thumb, track.DecreaseButton, track.IncreaseButton }
            .Any(part => part is not null && (ReferenceEquals(part, source) || part.IsVisualAncestorOf(source)));
    }

    /// <summary>Sets a slider to where the finger is along its track, as pressing the track itself does.</summary>
    private static void MoveSlider(Slider slider, PointerEventArgs e)
    {
        if (slider.GetVisualDescendants().OfType<Track>().FirstOrDefault() is not { } track || slider.Orientation != Avalonia.Layout.Orientation.Horizontal)
        {
            return;
        }

        var thumb = track.Thumb?.Bounds.Width ?? 0;
        var length = track.Bounds.Width - thumb;
        if (length <= 0)
        {
            return;
        }

        var share = Math.Clamp((e.GetPosition(track).X - thumb / 2) / length, 0, 1);
        if (slider.IsDirectionReversed)
        {
            share = 1 - share;
        }

        var value = slider.Minimum + share * (slider.Maximum - slider.Minimum);
        if (slider.IsSnapToTickEnabled && slider.TickFrequency > 0)
        {
            value = Math.Clamp(slider.Minimum + Math.Round((value - slider.Minimum) / slider.TickFrequency) * slider.TickFrequency, slider.Minimum, slider.Maximum);
        }

        slider.SetCurrentValue(RangeBase.ValueProperty, value);
    }

    private sealed record Hold(Pointer Pointer, Point From, bool Decided, bool Drives = false);
}
