using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Saldo.Core;
using Saldo.Presentation.Localization;
using Saldo.UI.Formatting;

namespace Saldo.UI.Controls;

/// <summary>What a <see cref="MonthCalendar"/> lets the user pick.</summary>
public enum CalendarPick
{
    /// <summary>A day.</summary>
    Day,

    /// <summary>A whole week, from the first day of the week the formats say: a click on any of its days picks it.</summary>
    Week,

    /// <summary>A month, from a year's twelve.</summary>
    Month,

    /// <summary>A year, from twelve at a time.</summary>
    Year,
}

/// <summary>
/// A calendar in a soft card, Saldo's own rather than Avalonia's: its month and day names are in
/// the interface language (Avalonia's Calendar takes them from the thread's culture, which Saldo
/// never sets), weeks start on the user's first day of the week (Format settings, read on every
/// <see cref="Show"/>), and it picks a day, a whole week, a month or a year. The
/// title steps up a level (days → months → years), as calendars do; arrows go back and forth.
/// <see cref="Picked"/> is raised with the start of what was picked.
/// </summary>
public sealed class MonthCalendar : UserControl
{
    private const double Cell = 36;

    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _titleButton;
    private readonly UniformGrid _grid = new();
    private CalendarPick _level = CalendarPick.Day;
    private DateOnly _shown = DateOnly.FromDateTime(DateTime.Today);

    public MonthCalendar()
    {
        _titleButton = new Button { Classes = { "Quiet" }, Content = _title, Padding = new Thickness(8, 4), HorizontalAlignment = HorizontalAlignment.Center };
        _titleButton.Click += (_, _) => StepUp();
        AutomationPropertiesHelper.SetName(_titleButton, "Calendar title");

        var previous = ArrowButton(Icons.ChevronLeft, "Previous", -1);
        var next = ArrowButton(Icons.ChevronRight, "Next", 1);

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(previous, Dock.Left);
        DockPanel.SetDock(next, Dock.Right);
        header.Children.Add(previous);
        header.Children.Add(next);
        header.Children.Add(_titleButton);

        var panel = new DockPanel { Width = Cell * 7 };
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);
        panel.Children.Add(_grid);

        Content = new Border
        {
            Classes = { "Popup" },
            Padding = new Thickness(10),
            Child = panel,
        };

        Focusable = true;
        Rebuild();
    }

    /// <summary>Raised with the first day of what was picked: the day, the week's first day, the month's first, the year's first.</summary>
    public event EventHandler<DateOnly>? Picked;

    /// <summary>Raised when Esc asks to close without picking.</summary>
    public event EventHandler? Cancelled;

    /// <summary>What is being picked.</summary>
    public CalendarPick Pick { get; private set; } = CalendarPick.Day;

    /// <summary>What is picked now, if anything: drawn as chosen.</summary>
    public DateOnly? Selected { get; private set; }

    /// <summary>Shows the calendar for a pick, opened at <paramref name="selected"/> or today.</summary>
    public void Show(CalendarPick pick, DateOnly? selected)
    {
        Pick = pick;
        Selected = selected;
        _level = pick == CalendarPick.Week ? CalendarPick.Day : pick;
        _shown = selected ?? DateOnly.FromDateTime(DateTime.Today);
        Rebuild();
    }

    private static CultureInfo Names
    {
        get
        {
            try
            {
                return CultureInfo.CreateSpecificCulture(Loc.Current.Tag);
            }
            catch (CultureNotFoundException)
            {
                return CultureInfo.InvariantCulture;
            }
        }
    }

    private Button ArrowButton(Geometry glyph, string name, int direction)
    {
        var button = new Button { Classes = { "Icon" }, Content = new Icon { Data = glyph } };
        AutomationPropertiesHelper.SetName(button, name);
        button.Click += (_, _) => Move(direction);
        return button;
    }

    private void Move(int direction)
    {
        _shown = _level switch
        {
            CalendarPick.Day => _shown.AddMonths(direction),
            CalendarPick.Month => _shown.AddYears(direction),
            _ => _shown.AddYears(12 * direction),
        };
        Rebuild();
    }

    private void StepUp()
    {
        if (_level == CalendarPick.Year)
        {
            return;
        }

        _level = _level == CalendarPick.Day ? CalendarPick.Month : CalendarPick.Year;
        Rebuild();
    }

    private void Rebuild()
    {
        var names = Names.DateTimeFormat;
        _grid.Children.Clear();
        var today = DateOnly.FromDateTime(DateTime.Today);

        switch (_level)
        {
            case CalendarPick.Day:
                _title.Text = $"{Capital(names.GetMonthName(_shown.Month))} {_shown.Year}";
                _grid.Columns = 7;
                for (var i = 0; i < 7; i++)
                {
                    var day = (DayOfWeek)(((int)FirstDay + i) % 7);
                    _grid.Children.Add(new TextBlock
                    {
                        Text = Capital(names.GetShortestDayName(day)),
                        Classes = { "Caption" },
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Height = 24,
                    });
                }

                var first = new DateOnly(_shown.Year, _shown.Month, 1);
                var start = Weeks.StartOf(first, FirstDay);
                for (var i = 0; i < 42; i++)
                {
                    var date = start.AddDays(i);
                    var chosen = Selected is { } s && (Pick == CalendarPick.Week ? WeekStart(s) == WeekStart(date) : s == date);
                    var cell = CellButton(date.Day.ToString(CultureInfo.InvariantCulture), chosen, date == today, date.Month != _shown.Month,
                        date.ToString("D", Names));
                    var picked = date;
                    cell.Click += (_, _) => Choose(picked);
                    _grid.Children.Add(cell);
                }

                break;

            case CalendarPick.Month:
                _title.Text = _shown.Year.ToString(CultureInfo.InvariantCulture);
                _grid.Columns = 3;
                for (var m = 1; m <= 12; m++)
                {
                    var month = new DateOnly(_shown.Year, m, 1);
                    var chosen = Selected is { } s && s.Year == month.Year && s.Month == m && Pick != CalendarPick.Year;
                    var cell = CellButton(Capital(names.GetAbbreviatedMonthName(m)), chosen, today.Year == month.Year && today.Month == m, false,
                        $"{Capital(names.GetMonthName(m))} {month.Year}");
                    cell.Height = Cell * 1.4;
                    cell.Click += (_, _) => Choose(month);
                    _grid.Children.Add(cell);
                }

                break;

            default:
                var firstYear = _shown.Year - _shown.Year % 12;
                _title.Text = $"{firstYear} – {firstYear + 11}";
                _grid.Columns = 3;
                for (var y = firstYear; y < firstYear + 12; y++)
                {
                    var year = new DateOnly(y, 1, 1);
                    var cell = CellButton(y.ToString(CultureInfo.InvariantCulture), Selected?.Year == y, today.Year == y, false, y.ToString(CultureInfo.InvariantCulture));
                    cell.Height = Cell * 1.4;
                    cell.Click += (_, _) => Choose(year);
                    _grid.Children.Add(cell);
                }

                break;
        }

        _titleButton.IsEnabled = _level != CalendarPick.Year;
    }

    private static Button CellButton(string text, bool chosen, bool today, bool faint, string name)
    {
        var button = new Button
        {
            Content = text,
            Classes = { "CalendarCell" },
            Width = double.NaN,
            Height = Cell,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        button.Classes.Set("Chosen", chosen);
        button.Classes.Set("Today", today);
        button.Classes.Set("Faint", faint);
        AutomationPropertiesHelper.SetName(button, name);
        return button;
    }

    /// <summary>A click on a cell: a day or week is picked at once; a month or year is picked, or opens, depending on what is being picked.</summary>
    private void Choose(DateOnly date)
    {
        switch (_level)
        {
            case CalendarPick.Day:
                Picked?.Invoke(this, Pick == CalendarPick.Week ? WeekStart(date) : date);
                break;
            case CalendarPick.Month when Pick == CalendarPick.Month:
                Picked?.Invoke(this, date);
                break;
            case CalendarPick.Month:
                _shown = new DateOnly(date.Year, date.Month, Math.Min(_shown.Day, DateTime.DaysInMonth(date.Year, date.Month)));
                _level = CalendarPick.Day;
                Rebuild();
                break;
            case CalendarPick.Year when Pick == CalendarPick.Year:
                Picked?.Invoke(this, date);
                break;
            default:
                _shown = new DateOnly(date.Year, _shown.Month, 1);
                _level = CalendarPick.Month;
                Rebuild();
                break;
        }
    }

    /// <summary>The day weeks start on, from the formats in use.</summary>
    private static DayOfWeek FirstDay => UiFormat.Current.Settings.FirstDayOfWeek;

    private static DateOnly WeekStart(DateOnly date) => Weeks.StartOf(date, FirstDay);

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.InvariantCulture) + text[1..];

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.Key)
        {
            case Key.Escape:
                Cancelled?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                break;
            case Key.PageUp:
                Move(-1);
                e.Handled = true;
                break;
            case Key.PageDown:
                Move(1);
                e.Handled = true;
                break;
        }
    }
}

/// <summary>Sets an element's automation name from code, in English, for the UI tests and screen readers.</summary>
internal static class AutomationPropertiesHelper
{
    public static void SetName(StyledElement element, string name) =>
        Avalonia.Automation.AutomationProperties.SetName(element, name);
}
