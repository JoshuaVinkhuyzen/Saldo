using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Saldo.Presentation.ViewModels;

namespace Saldo.UI.Controls;

/// <summary>
/// Picks the period the Ledger shows — a day, a whole week, a month or a year — from a calendar
/// under a field that says the period in words. <see cref="Date"/> is the period's first day.
/// </summary>
public sealed class PeriodPicker : UserControl
{
    public static readonly StyledProperty<DateOnly> DateProperty =
        AvaloniaProperty.Register<PeriodPicker, DateOnly>(nameof(Date), DateOnly.FromDateTime(DateTime.Today), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<PeriodPickerMode> ModeProperty =
        AvaloniaProperty.Register<PeriodPicker, PeriodPickerMode>(nameof(Mode));

    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<PeriodPicker, string?>(nameof(Label));

    private readonly Button _field;
    private readonly TextBlock _label = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 6, 0) };
    private readonly Popup _popup;
    private readonly MonthCalendar _calendar = new();

    public PeriodPicker()
    {
        var glyph = new Icon
        {
            Data = Icons.Calendar,
            Margin = new Thickness(8, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        glyph.Bind(Icon.ForegroundProperty, glyph.GetResourceObservable("InkMuted", v => v as IBrush));
        var inside = new DockPanel();
        DockPanel.SetDock(glyph, Dock.Right);
        inside.Children.Add(glyph);
        inside.Children.Add(_label);

        _field = new Button
        {
            Classes = { "FieldButton" },
            Content = inside,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(_field, "Period date");
        _field.Click += (_, _) => Open();

        _popup = new Popup
        {
            Child = _calendar,
            PlacementTarget = _field,
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            VerticalOffset = 2,
            IsLightDismissEnabled = true,
        };
        _popup.Opened += (_, _) => _field.Classes.Set("Open", true);
        _popup.Closed += (_, _) => _field.Classes.Set("Open", false);

        _calendar.Picked += (_, start) =>
        {
            SetCurrentValue(DateProperty, start);
            _popup.IsOpen = false;
            _field.Focus();
        };
        _calendar.Cancelled += (_, _) =>
        {
            _popup.IsOpen = false;
            _field.Focus();
        };

        Content = new Panel { Children = { _field, _popup } };
    }

    /// <summary>The first day of the period shown.</summary>
    public DateOnly Date
    {
        get => GetValue(DateProperty);
        set => SetValue(DateProperty, value);
    }

    /// <summary>What kind of period is picked.</summary>
    public PeriodPickerMode Mode
    {
        get => GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    /// <summary>The period in words, shown in the field.</summary>
    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LabelProperty)
        {
            _label.Text = Label;
            AutomationProperties.SetHelpText(_field, Label);
        }
    }

    private void Open()
    {
        _calendar.Show(
            Mode switch
            {
                PeriodPickerMode.Week => CalendarPick.Week,
                PeriodPickerMode.Month => CalendarPick.Month,
                PeriodPickerMode.Year => CalendarPick.Year,
                _ => CalendarPick.Day,
            },
            Date);
        _popup.IsOpen = true;
        _calendar.Focus();
    }
}
