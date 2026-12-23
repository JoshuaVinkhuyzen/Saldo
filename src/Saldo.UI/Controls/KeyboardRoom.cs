using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Saldo.UI.Controls;

/// <summary>
/// Makes room for a phone's on-screen keyboard. The system draws it over the app and gives it no
/// room, so while it is up everything Saldo shows ends where the keyboard starts: the page, the
/// dialogs, and the lists that drop down over either. The field being typed in is then scrolled
/// into sight.
/// <para>
/// One place does it for all of them (after 0.6.0). Until then only the dialogs moved
/// (A-H2, 0.4.0), so the currency list opened partly behind the keyboard and a field low on a page
/// stayed under it.
/// </para>
/// </summary>
/// <remarks>
/// The room is taken from the window's <see cref="VisualLayerManager"/>, which holds the app and
/// the layer its popups are placed in: a popup is kept inside that layer, so it stays clear of the
/// keyboard as well. It is the keyboard's own height, never worked out from where something is on
/// screen now, which would already have moved for it: a keyboard that changes height while it is
/// up (letters after numbers, a row of suggestions) would then be measured against the wrong foot.
/// </remarks>
public sealed class KeyboardRoom
{
    /// <summary>
    /// How much under a field is shown along with it: a search box is no use without its first
    /// results. Never more than fits (the field itself comes first).
    /// </summary>
    public static readonly AttachedProperty<double> BelowProperty =
        AvaloniaProperty.RegisterAttached<KeyboardRoom, Control, double>("Below");

    public static double GetBelow(Control control) => control.GetValue(BelowProperty);

    public static void SetBelow(Control control, double value) => control.SetValue(BelowProperty, value);

    private readonly TopLevel _top;
    private readonly IInputPane? _keyboard;
    private readonly Action<bool> _changed;

    /// <param name="keyboard">The window's <see cref="TopLevel.InputPane"/>; none where there is no on-screen keyboard.</param>
    /// <param name="changed">Told whether the keyboard is up, before anything is laid out for it.</param>
    public KeyboardRoom(TopLevel top, IInputPane? keyboard, Action<bool> changed)
    {
        _top = top;
        _changed = changed;
        _keyboard = keyboard;
        if (_keyboard is not null)
        {
            _keyboard.StateChanged += OnKeyboardChanged;
            _top.AddHandler(InputElement.GotFocusEvent, OnGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
            Fit();
        }
    }

    /// <summary>What the keyboard takes of the window's height now; 0 when it is down.</summary>
    public double Height { get; private set; }

    /// <summary>Whether the keyboard is up.</summary>
    public bool IsUp => Height > 0;

    /// <summary>Stops listening, and gives the room back.</summary>
    public void Release()
    {
        if (_keyboard is null)
        {
            return;
        }

        _keyboard.StateChanged -= OnKeyboardChanged;
        _top.RemoveHandler(InputElement.GotFocusEvent, OnGotFocus);
        Take(0);
    }

    private void OnKeyboardChanged(object? sender, InputPaneStateEventArgs e) => Fit();

    private void Fit() => Take(_keyboard is { State: InputPaneState.Open } keyboard ? keyboard.OccludedRect.Height : 0);

    private void Take(double height)
    {
        Height = height;
        _changed(IsUp);
        if (_top.GetVisualDescendants().OfType<VisualLayerManager>().FirstOrDefault() is { } layers)
        {
            layers.Margin = new Thickness(0, 0, 0, height);
        }

        if (IsUp)
        {
            ShowFocused();
        }
    }

    // Moving from field to field while the keyboard stays up.
    private void OnGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (IsUp)
        {
            ShowFocused();
        }
    }

    /// <summary>Once laid out above the keyboard, scrolls the field being typed in into sight.</summary>
    private void ShowFocused() => Dispatcher.UIThread.Post(() =>
    {
        if (_top.FocusManager?.GetFocusedElement() is not Control field)
        {
            return;
        }

        var size = field.Bounds.Size;
        var room = field.FindAncestorOfType<ScrollViewer>()?.Viewport.Height ?? 0;
        var below = Math.Clamp(room - size.Height, 0, GetBelow(field));
        field.BringIntoView(new Rect(size.WithHeight(size.Height + below)));
    }, DispatcherPriority.Loaded);
}
