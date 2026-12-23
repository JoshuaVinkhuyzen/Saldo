using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Saldo.Core.Formatting;
using Saldo.Presentation.Localization;

namespace Saldo.UI.Controls;

/// <summary>
/// Picks the currency from a searchable list (<see cref="Currencies"/>): by code, name, country or
/// Dutch name, ignoring case and accents. A short text matching nothing can be used as a symbol of
/// its own.
/// </summary>
public partial class CurrencyPicker : UserControl
{
    public static readonly StyledProperty<string> SymbolProperty =
        AvaloniaProperty.Register<CurrencyPicker, string>(nameof(Symbol), "€", defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> CodeProperty =
        AvaloniaProperty.Register<CurrencyPicker, string>(nameof(Code), "EUR", defaultBindingMode: BindingMode.TwoWay);

    /// <summary>
    /// For the currency of one amount: narrow, showing the code ("£ GBP") instead of the name, out of
    /// the Tab order, and without symbols of the user's own, which have no exchange rate.
    /// </summary>
    public static readonly StyledProperty<bool> IsCompactProperty =
        AvaloniaProperty.Register<CurrencyPicker, bool>(nameof(IsCompact));

    public CurrencyPicker()
    {
        InitializeComponent();
        Field.Click += (_, _) => Open();
        Field.AddHandler(KeyDownEvent, OnFieldKeyDown, RoutingStrategies.Tunnel);
        Popup.Opened += (_, _) =>
        {
            Field.Classes.Set("Open", true);
            FollowKeyboard();
        };
        Popup.Closed += (_, _) =>
        {
            Field.Classes.Set("Open", false);
            _room?.PropertyChanged -= OnRoomChanged;
            _room = null;
        };
        Search.TextChanged += (_, _) => Filter();
        Search.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
        Results.Tapped += (_, e) =>
        {
            if (e.Source is Control { DataContext: { } item } && item is Currency or Custom)
            {
                Choose(item);
            }
        };
        Results.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Choose(Results.SelectedItem);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        Loc.Changed += (_, _) => ShowChoice();
    }

    public string Symbol
    {
        get => GetValue(SymbolProperty);
        set => SetValue(SymbolProperty, value);
    }

    public string Code
    {
        get => GetValue(CodeProperty);
        set => SetValue(CodeProperty, value);
    }

    public bool IsCompact
    {
        get => GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SymbolProperty || change.Property == CodeProperty || change.Property == IsCompactProperty)
        {
            ShowChoice();
        }
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        ShowChoice();
    }

    private void ShowChoice()
    {
        var currency = Currencies.All.FirstOrDefault(c => c.Code == Code && c.Symbol == Symbol) ?? Currencies.FindBySymbol(Symbol);
        FieldSymbol.Text = Symbol;
        FieldSymbol.MinWidth = IsCompact ? 0 : 26;
        Field.IsTabStop = !IsCompact;
        FieldName.Text = IsCompact ? Code : currency is null ? Loc.T("Your own symbol") : $"{currency.Name} ({currency.Code})";
        FieldName.Classes.Set("Muted", currency is null);
    }

    private void Open()
    {
        Search.Text = string.Empty;
        Filter();
        Popup.IsOpen = true;
        Search.Focus();
    }

    // Where a phone's keyboard takes its room from (Controls/KeyboardRoom), while the list is open.
    private VisualLayerManager? _room;

    private void FollowKeyboard()
    {
        _room = this.FindAncestorOfType<VisualLayerManager>();
        _room?.PropertyChanged += OnRoomChanged;
        FitAboveKeyboard();
    }

    private void OnRoomChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == BoundsProperty)
        {
            Dispatcher.UIThread.Post(FitAboveKeyboard, DispatcherPriority.Loaded);
        }
    }

    /// <summary>
    /// Puts the open list above a phone's keyboard, and keeps the search box where it then is. An
    /// open popup is not placed again when the room around it changes, so it stayed half behind the
    /// keyboard; and placed against the keyboard, a list that shrinks to what is found would move
    /// the box with every letter typed. So while the keyboard is up the list has one height.
    /// </summary>
    private void FitAboveKeyboard()
    {
        if (_room is null || !Popup.IsOpen)
        {
            return;
        }

        var typing = _room.Margin.Bottom > 0;
        var edges = TopLevel.GetTopLevel(this)?.InsetsManager?.SafeAreaPadding ?? default;
        var around = Search.Bounds.Height + 60 + edges.Top + edges.Bottom;
        Results.Height = typing ? Math.Clamp(_room.Bounds.Height - around, 60, Results.MaxHeight) : double.NaN;

        // Each change of the rectangle it is placed by places it afresh.
        Popup.PlacementRect = null;
        Popup.PlacementRect = new Rect(Field.Bounds.Size);
    }

    // Closing from the keyboard, or by choosing, puts the focus back on the field.
    private void CloseToField()
    {
        Popup.IsOpen = false;
        Field.Focus();
    }

    // Down, F4 or Alt+Down opens the list, as on any drop-down.
    private void OnFieldKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Down or Key.F4)
        {
            Open();
            e.Handled = true;
        }
    }

    private void Filter()
    {
        var text = (Search.Text ?? string.Empty).Trim();
        var items = Currencies.Search(text).Cast<object>().ToList();

        // A short text that is not already a listed symbol can be used as one: "Bs.", "Ksh".
        if (!IsCompact && text.Length is >= 1 and <= 5 && !text.Any(char.IsDigit) && Currencies.FindBySymbol(text) is null)
        {
            items.Add(new Custom(text));
        }

        Results.ItemsSource = items;
        Results.SelectedIndex = items.Count > 0 ? 0 : -1;
        NoMatch.IsVisible = items.Count == 0;
        NoMatch.Text = Loc.F("No currency matches “{0}”.", text);
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        var count = Results.ItemCount;
        switch (e.Key)
        {
            case Key.Down when count > 0:
                Results.SelectedIndex = Math.Min(Results.SelectedIndex + 1, count - 1);
                Results.ScrollIntoView(Results.SelectedIndex);
                e.Handled = true;
                break;
            case Key.Up when count > 0:
                Results.SelectedIndex = Math.Max(Results.SelectedIndex - 1, 0);
                Results.ScrollIntoView(Results.SelectedIndex);
                e.Handled = true;
                break;
            case Key.Enter:
                Choose(Results.SelectedItem);
                e.Handled = true;
                break;
            case Key.Escape:
                CloseToField();
                e.Handled = true;
                break;
            case Key.Tab:
                // Tab moves on from the field, not round inside the list.
                CloseToField();
                break;
        }
    }

    private void Choose(object? item)
    {
        switch (item)
        {
            case Currency currency:
                SetCurrentValue(CodeProperty, currency.Code);
                SetCurrentValue(SymbolProperty, currency.Symbol);
                break;
            case Custom custom:
                SetCurrentValue(CodeProperty, string.Empty);
                SetCurrentValue(SymbolProperty, custom.Symbol);
                break;
            default:
                return;
        }

        CloseToField();
    }

    /// <summary>The "use what I typed" row, kept apart from real currencies.</summary>
    private sealed record Custom(string Symbol)
    {
        public string Name => Loc.F("Use “{0}” as the symbol", Symbol);

        public string Code => string.Empty;
    }
}
