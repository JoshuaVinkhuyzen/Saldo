using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Saldo.Core;
using Saldo.Presentation.Localization;

namespace Saldo.UI.Controls;

/// <summary>
/// Typing on a drop-down searches its list (after 0.6.0, Joshua): the list opens and shows only
/// the items that hold every word typed, matched as <see cref="TextQuery"/> matches (case and
/// accents aside, anywhere in the name), with the first one highlighted for Enter. What was typed
/// shows above the drop-down; Backspace takes a letter back, and closing the list clears it.
/// </summary>
/// <remarks>
/// Switched on by a style, never on the element (<c>ComboBox.Search</c> in <c>Themes/Saldo.axaml</c>),
/// so the phone can switch it off: a touch screen has no keyboard to type with until a text field
/// asks for one, and a drop-down never does. An item is matched by its <c>ToString()</c>, which the
/// view models' choices give as their label. Nothing here changes the selection until an item is
/// chosen, as with any drop-down.
/// </remarks>
public static class TypeToSearch
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ComboBox, bool>("IsEnabled", typeof(TypeToSearch));

    private static readonly ConditionalWeakTable<ComboBox, State> States = new();

    static TypeToSearch()
    {
        IsEnabledProperty.Changed.AddClassHandler<ComboBox>((combo, e) =>
        {
            if (e.GetNewValue<bool>())
            {
                Attach(combo);
            }
            else
            {
                Detach(combo);
            }
        });
    }

    public static bool GetIsEnabled(ComboBox element) => element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(ComboBox element, bool value) => element.SetValue(IsEnabledProperty, value);

    /// <summary>What has been typed since the list opened; empty when nothing is being searched.</summary>
    public static string GetQuery(ComboBox combo) => States.TryGetValue(combo, out var state) ? state.Query : string.Empty;

    private static void Attach(ComboBox combo)
    {
        if (States.TryGetValue(combo, out _))
        {
            return;
        }

        States.Add(combo, new State());
        // Tunnel, so this comes before the drop-down's own "jump to the first item starting with"
        // and also catches typing while an item in the open list has the focus.
        combo.AddHandler(InputElement.TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
        combo.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        combo.DropDownClosed += OnDropDownClosed;
        combo.ContainerPrepared += OnContainerPrepared;
    }

    private static void Detach(ComboBox combo)
    {
        if (!States.TryGetValue(combo, out _))
        {
            return;
        }

        Reset(combo);
        combo.RemoveHandler(InputElement.TextInputEvent, OnTextInput);
        combo.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
        combo.DropDownClosed -= OnDropDownClosed;
        combo.ContainerPrepared -= OnContainerPrepared;
        States.Remove(combo);
    }

    private static void OnTextInput(object? sender, TextInputEventArgs e)
    {
        if (sender is not ComboBox combo || !States.TryGetValue(combo, out var state)
            || string.IsNullOrEmpty(e.Text) || e.Text.Any(char.IsControl))
        {
            return;
        }

        // A space before anything is typed is the drop-down's own "open".
        if (state.Query.Length == 0 && string.IsNullOrWhiteSpace(e.Text))
        {
            return;
        }

        state.Query += e.Text;
        e.Handled = true;
        Apply(combo, state);
    }

    private static void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not ComboBox combo || !States.TryGetValue(combo, out var state) || state.Query.Length == 0)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Back:
                state.Query = state.Query[..^1];
                e.Handled = true;
                Apply(combo, state);
                break;
            case Key.Space:
                // A space between words is typed, not "choose this item".
                e.Handled = true;
                break;
            case Key.Tab when combo.IsDropDownOpen:
                // Tab takes the highlighted match, as Enter does, and moves on to the next field
                // ("gro", Tab: Groceries, and on to the description). The focus is on an item in the
                // list, so the drop-down's own Tab would only go round inside it.
                e.Handled = true;
                ChooseAndMoveOn(combo, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                break;
        }
    }

    private static void ChooseAndMoveOn(ComboBox combo, bool back)
    {
        if (TopLevel.GetTopLevel(combo)?.FocusManager?.GetFocusedElement() is Control { IsVisible: true } focused
            && combo.IndexFromContainer(focused) is >= 0 and var index)
        {
            combo.SelectedIndex = index;
        }

        combo.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false);
        combo.Focus(NavigationMethod.Tab);
        TopLevel.GetTopLevel(combo)?.FocusManager?.TryMoveFocus(back ? NavigationDirection.Previous : NavigationDirection.Next);
    }

    private static void OnDropDownClosed(object? sender, EventArgs e)
    {
        if (sender is ComboBox combo)
        {
            Reset(combo);
        }
    }

    // A list scrolled far enough makes items as they come into sight; each is matched as it comes.
    private static void OnContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (sender is ComboBox combo && States.TryGetValue(combo, out var state))
        {
            e.Container.IsVisible = Matches(TextQuery.Parse(state.Query), combo.Items[e.Index]);
        }
    }

    private static void Apply(ComboBox combo, State state)
    {
        ShowQuery(combo, state.Query);
        if (!combo.IsDropDownOpen)
        {
            combo.SetCurrentValue(ComboBox.IsDropDownOpenProperty, true);
        }

        // The list's items are made as it opens, so match them once they are there.
        var version = ++state.Version;
        Dispatcher.UIThread.Post(() =>
        {
            if (version == state.Version && combo.IsDropDownOpen)
            {
                Filter(combo, state);
            }
        }, DispatcherPriority.Loaded);
    }

    private static void Filter(ComboBox combo, State state)
    {
        var query = TextQuery.Parse(state.Query);
        Control? first = null;
        var shown = 0;
        for (var i = 0; i < combo.ItemCount; i++)
        {
            var matches = Matches(query, combo.Items[i]);
            if (matches)
            {
                shown++;
            }

            if (combo.ContainerFromIndex(i) is { } container)
            {
                container.IsVisible = matches;
                if (matches && first is null)
                {
                    first = container;
                }
            }
        }

        if (shown == 0)
        {
            ShowQuery(combo, state.Query, nothing: true);
        }

        // The first match takes the focus, so Enter chooses it and Up and Down move among the matches.
        first?.Focus(NavigationMethod.Directional);
    }

    private static bool Matches(TextQuery query, object? item) => query.IsEmpty || query.Matches(item?.ToString());

    // What was typed, in a tip above the drop-down (the list opens below it).
    private static void ShowQuery(ComboBox combo, string query, bool nothing = false)
    {
        if (query.Length == 0)
        {
            ToolTip.SetIsOpen(combo, false);
            combo.ClearValue(ToolTip.TipProperty);
            return;
        }

        ToolTip.SetPlacement(combo, PlacementMode.Top);
        ToolTip.SetTip(combo, nothing ? Loc.F("Nothing matches {0}.", $"“{query}”") : Loc.F("Search: {0}", query));
        ToolTip.SetIsOpen(combo, true);
    }

    private static void Reset(ComboBox combo)
    {
        if (!States.TryGetValue(combo, out var state))
        {
            return;
        }

        state.Query = string.Empty;
        state.Version++;
        ShowQuery(combo, string.Empty);
        for (var i = 0; i < combo.ItemCount; i++)
        {
            if (combo.ContainerFromIndex(i) is { } container)
            {
                container.IsVisible = true;
            }
        }
    }

    private sealed class State
    {
        public string Query { get; set; } = string.Empty;

        public int Version { get; set; }
    }
}
