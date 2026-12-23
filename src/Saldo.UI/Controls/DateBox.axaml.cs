using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Saldo.Presentation.Localization;
using Saldo.UI.Formatting;

namespace Saldo.UI.Controls;

/// <summary>
/// A date field: type the date or pick it from a calendar. Never a DatePicker, which takes its
/// format from a culture and drops what it cannot read.
/// <list type="bullet">
/// <item>the text is written and read by the app's own formatter, in the format that is set — and
/// read loosely, so "11-9-2026" is understood where "2026-09-11" is the format;</item>
/// <item>a text that is no date stays in the box, outlined, with a line saying how to write one;
/// <see cref="Date"/> keeps its last value and <see cref="HasError"/> tells the dialog;</item>
/// <item>the calendar speaks the interface language (<see cref="MonthCalendar"/>).</item>
/// </list>
/// </summary>
public partial class DateBox : UserControl
{
    public static readonly StyledProperty<DateOnly?> DateProperty =
        AvaloniaProperty.Register<DateBox, DateOnly?>(nameof(Date), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> AllowEmptyProperty =
        AvaloniaProperty.Register<DateBox, bool>(nameof(AllowEmpty));

    public static readonly StyledProperty<bool> HasErrorProperty =
        AvaloniaProperty.Register<DateBox, bool>(nameof(HasError), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> HintProperty =
        AvaloniaProperty.Register<DateBox, string?>(nameof(Hint));

    public static readonly StyledProperty<string> AutomationNameProperty =
        AvaloniaProperty.Register<DateBox, string>(nameof(AutomationName), "Date");

    // Set while the control writes the text itself.
    private bool _writing;

    public DateBox()
    {
        InitializeComponent();

        Input.TextChanged += (_, _) => OnTextChanged();
        Input.LostFocus += (_, _) => Commit();
        Input.AddHandler(KeyDownEvent, OnInputKeyDown, RoutingStrategies.Tunnel);
        OpenButton.Click += (_, _) => OpenCalendar();
        CalendarPopup.Opened += (_, _) => Frame.Classes.Set("Open", true);
        CalendarPopup.Closed += (_, _) => Frame.Classes.Set("Open", false);
        Picker.Picked += (_, date) =>
        {
            ClearError();
            SetCurrentValue(DateProperty, date);
            Write(UiFormat.Current.FormatDate(date));
            CalendarPopup.IsOpen = false;
            Input.Focus();
        };
        Picker.Cancelled += (_, _) =>
        {
            CalendarPopup.IsOpen = false;
            Input.Focus();
        };
    }

    /// <summary>The date chosen, or null while the box is empty (only when <see cref="AllowEmpty"/>).</summary>
    public DateOnly? Date
    {
        get => GetValue(DateProperty);
        set => SetValue(DateProperty, value);
    }

    /// <summary>Whether the box may be left empty, as a filter's "from" and "to" may.</summary>
    public bool AllowEmpty
    {
        get => GetValue(AllowEmptyProperty);
        set => SetValue(AllowEmptyProperty, value);
    }

    /// <summary>True while the text in the box cannot be read as a date.</summary>
    public bool HasError
    {
        get => GetValue(HasErrorProperty);
        set => SetValue(HasErrorProperty, value);
    }

    /// <summary>Grey text in the empty box.</summary>
    public string? Hint
    {
        get => GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }

    /// <summary>What the box is called for the UI tests and screen readers, in English.</summary>
    public string AutomationName
    {
        get => GetValue(AutomationNameProperty);
        set => SetValue(AutomationNameProperty, value);
    }

    /// <summary>Puts the caret in the text.</summary>
    public void FocusInput()
    {
        Input.Focus();
        Input.SelectAll();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DateProperty)
        {
            ShowDate();
        }
        else if (change.Property == HintProperty)
        {
            Input.PlaceholderText = Hint;
        }
        else if (change.Property == AutomationNameProperty)
        {
            AutomationProperties.SetName(Input, AutomationName);
        }
        else if (change.Property == HasErrorProperty)
        {
            Frame.Classes.Set("Invalid", HasError);
        }
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        AutomationProperties.SetName(Input, AutomationName);
        ShowDate();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        ErrorPopup.IsOpen = false;
    }

    private void OpenCalendar()
    {
        ErrorPopup.IsOpen = false;
        Picker.Show(CalendarPick.Day, Date);
        CalendarPopup.IsOpen = true;
        Picker.Focus();
    }

    private void ShowDate()
    {
        // Leave alone what the user is in the middle of typing.
        if (Input.IsFocused && HasError)
        {
            return;
        }

        Write(Date is { } date ? UiFormat.Current.FormatDate(date) : string.Empty);
        ClearError();
    }

    private void Write(string text)
    {
        _writing = true;
        try
        {
            Input.Text = text;
        }
        finally
        {
            _writing = false;
        }
    }

    // A date typed out in full, exactly in the set format, counts at once — no need to leave the
    // box first. Anything looser waits until the user is done (Enter, or moving on).
    private void OnTextChanged()
    {
        if (_writing)
        {
            return;
        }

        var text = (Input.Text ?? string.Empty).Trim();
        if (DateOnly.TryParseExact(text, UiFormat.Current.Settings.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            ClearError();
            SetCurrentValue(DateProperty, date);
        }
        else if (HasError && text.Length == 0 && AllowEmpty)
        {
            ClearError();
            SetCurrentValue(DateProperty, null);
        }
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            // Enter also presses a dialog's default button. It may only go on to do that when the
            // date was read; otherwise Save would run with a date the user did not type.
            case Key.Enter:
                if (!Commit())
                {
                    e.Handled = true;
                }

                break;
            case Key.Down when e.KeyModifiers.HasFlag(KeyModifiers.Alt):
            case Key.F4:
                OpenCalendar();
                e.Handled = true;
                break;

            // A day earlier or later with the arrow keys, as in a spreadsheet's date cell.
            case Key.Up when Date is { } date && !HasError:
                SetCurrentValue(DateProperty, date.AddDays(1));
                e.Handled = true;
                break;
            case Key.Down when Date is { } date && !HasError:
                SetCurrentValue(DateProperty, date.AddDays(-1));
                e.Handled = true;
                break;
        }
    }

    /// <summary>Reads the text. False when it is not a date; the box then says so and keeps the text.</summary>
    private bool Commit()
    {
        var text = (Input.Text ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            if (AllowEmpty)
            {
                ClearError();
                SetCurrentValue(DateProperty, null);
                return true;
            }

            // Nothing typed where a date is needed: put the last one back rather than complain.
            ClearError();
            Write(Date is { } current ? UiFormat.Current.FormatDate(current) : string.Empty);
            return Date is not null;
        }

        if (UiFormat.Current.TryParseDate(text, out var date))
        {
            ClearError();
            SetCurrentValue(DateProperty, date);

            // Show it the way it was understood: "11-9-2026" becomes "2026-09-11".
            Write(UiFormat.Current.FormatDate(date));
            return true;
        }

        var example = UiFormat.Current.FormatDate(DateOnly.FromDateTime(DateTime.Today));
        ErrorLabel.Text = Loc.F("That is not a date Saldo can read. Write it like {0}.", example);
        SetCurrentValue(HasErrorProperty, true);
        ErrorPopup.IsOpen = IsEffectivelyVisible;
        return false;
    }

    private void ClearError()
    {
        if (HasError)
        {
            SetCurrentValue(HasErrorProperty, false);
        }

        ErrorPopup.IsOpen = false;
    }
}
