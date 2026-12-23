using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Layout;
using Avalonia.Media;

namespace Saldo.UI.Controls;

/// <summary>
/// The shell's top layer, where dialogs are shown over the page: each one a card in the middle,
/// with the page dimmed behind it. A dialog opened from a dialog (New category from the entry
/// dialog) goes on top of it. Esc closes the top one, as a cancel.
/// <para>
/// While a phone's keyboard is up the layer ends above it, as everything does (<see cref="KeyboardRoom"/>):
/// a dialog taller than what is left scrolls, and the field being typed in is scrolled into view.
/// </para>
/// </summary>
public sealed class DialogLayer : Panel
{
    private readonly List<(Control View, Control Frame, Action Dismiss)> _open = [];

    public DialogLayer()
    {
        IsVisible = false;

        // A dialog is never wider than the screen it is on: on a phone it fills the width.
        SizeChanged += (_, _) =>
        {
            foreach (var (view, _, _) in _open)
            {
                Fit(view);
            }
        };
    }

    /// <summary>
    /// A dialog that scrolls inside itself, so its buttons stay in sight: it is never higher than
    /// the screen either. The others scroll whole.
    /// </summary>
    public static readonly AttachedProperty<bool> FitsHeightProperty =
        AvaloniaProperty.RegisterAttached<DialogLayer, Control, bool>("FitsHeight");

    public static bool GetFitsHeight(Control control) => control.GetValue(FitsHeightProperty);

    public static void SetFitsHeight(Control control, bool value) => control.SetValue(FitsHeightProperty, value);

    private void Fit(Control view)
    {
        if (Bounds.Width > 0)
        {
            view.MaxWidth = Math.Max(240, Bounds.Width - 32);
        }

        if (Bounds.Height > 0 && GetFitsHeight(view))
        {
            // Never so low that nothing is left between the title and the buttons.
            view.MaxHeight = Math.Max(240, Bounds.Height - 32);
        }
    }

    private TaskCompletionSource? _cleared;

    /// <summary>Done at once with no dialog open, else when the last one has closed.</summary>
    public Task WhenClearAsync() => HasDialog ? (_cleared ??= new TaskCompletionSource()).Task : Task.CompletedTask;

    public bool HasDialog => _open.Count > 0;

    /// <summary>Closes the top dialog as a cancel, as Esc or a phone's Back does.</summary>
    public void DismissTop()
    {
        if (_open.Count > 0)
        {
            _open[^1].Dismiss();
        }
    }

    public void Push(Control view, Action dismiss)
    {
        var scrim = new Border();
        scrim.Bind(Border.BackgroundProperty, this.GetResourceObservable("Scrim"));

        var card = new ScrollViewer
        {
            Content = view,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Margin = new Thickness(16),
        };

        Fit(view);

        // Enter and Esc belong to the dialog on top (0.6.0, feedback-2026-11-27): a button's
        // IsDefault and IsCancel listen to the whole window, and the first one to hear the key
        // wins, so Enter in New subcategory saved the entry beneath it. The one beneath goes
        // quiet until it is on top again.
        if (_open.Count > 0)
        {
            Silence(_open[^1].View);
        }

        var frame = new Panel { Children = { scrim, card } };

        // Tab goes round in the dialog, never on to the page or the dialog under it.
        KeyboardNavigation.SetTabNavigation(frame, KeyboardNavigationMode.Cycle);
        _open.Add((view, frame, dismiss));
        Children.Add(frame);
        IsVisible = true;

        // The page underneath must not take the keyboard while a dialog is up.
        view.AttachedToVisualTree += (_, _) => view.Focus();
    }

    public void Remove(Control view)
    {
        var index = _open.FindIndex(o => ReferenceEquals(o.View, view));
        if (index < 0)
        {
            return;
        }

        Children.Remove(_open[index].Frame);
        _silenced.Remove(_open[index].View);
        _open.RemoveAt(index);
        IsVisible = _open.Count > 0;
        if (index == _open.Count && _open.Count > 0)
        {
            Unsilence(_open[^1].View);
        }

        if (_open.Count == 0)
        {
            var cleared = _cleared;
            _cleared = null;
            cleared?.TrySetResult();
        }
    }

    // The buttons a covered dialog had answering Enter and Esc, given back when it is on top again.
    private readonly Dictionary<Control, List<(Button Button, bool Default, bool Cancel)>> _silenced = [];

    private void Silence(Control view)
    {
        var buttons = new List<(Button, bool, bool)>();
        foreach (var button in view.GetVisualDescendants().OfType<Button>())
        {
            if (button.IsDefault || button.IsCancel)
            {
                buttons.Add((button, button.IsDefault, button.IsCancel));
                button.IsDefault = false;
                button.IsCancel = false;
            }
        }

        _silenced[view] = buttons;
    }

    private void Unsilence(Control view)
    {
        if (!_silenced.Remove(view, out var buttons))
        {
            return;
        }

        foreach (var (button, isDefault, isCancel) in buttons)
        {
            button.IsDefault = isDefault;
            button.IsCancel = isCancel;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && _open.Count > 0)
        {
            _open[^1].Dismiss();
            e.Handled = true;
        }
    }
}
