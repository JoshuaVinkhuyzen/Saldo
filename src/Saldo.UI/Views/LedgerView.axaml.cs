using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Saldo.Presentation.Localization;
using Saldo.Presentation.ViewModels;
using Saldo.UI.Controls;

namespace Saldo.UI.Views;

public partial class LedgerView : UserControl
{
    // The running total's plot takes what the page can spare once the entries have their room: at
    // most PlotHeight, never under PlotMinHeight, and below that the chart folds away by itself.
    // "Their room" is the table's header and EntryRows rows (0.5.0: on a 1280 × 800 tablet the
    // chart left two). The sizes are those of the table's rows and its card.
    private const double PlotHeight = 150;
    private const double PlotMinHeight = 64;
    private const int EntryRows = 4;
    private const double EntryRowHeight = 39;
    private const double EntriesCardFrame = 20 + 12 + 45; // its bottom margin, its padding, the header row
    private const double ChartAreaFrame = 33;             // what the chart's area adds to the plot: its margin and the dates under it
    private const double PlotInset = CurveChart.Inset;

    private static readonly TimeSpan GlowTime = TimeSpan.FromMilliseconds(1900);

    private LedgerViewModel? _viewModel;
    private bool _tooShortForChart;
    private double _fitted = -1;
    private bool _fittedFolded;

    // Where the pointer rests on the plot, so the readout can follow a new line under it.
    private Point? _pointer;

    // Set while the view itself changes the table's selection, so it is not reported back.
    private bool _syncingSelection;

    public LedgerView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => FitChart();

        // The running total's options close once one of them opens a dialog; a scale chosen
        // leaves them open, so the line can be seen to change.
        RunningOptionsCard.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Button and not RadioButton)
            {
                RunningOptionsPopup.IsOpen = false;
            }
        });

        // What sits above the entries changes without the window doing so (a filter's summary, a
        // starting balance's line, a language), and the chart gives or takes room to match.
        LayoutUpdated += (_, _) => FitChart();
        PlotHost.PointerMoved += (_, e) => ShowHover((_pointer = e.GetPosition(PlotHost)).Value);
        PlotHost.PointerExited += (_, _) =>
        {
            _pointer = null;
            HoverLayer.IsVisible = false;
        };
        EntriesGrid.AddHandler(KeyDownEvent, OnGridKeyDown, RoutingStrategies.Tunnel);
        EntriesGrid.AddHandler(PointerPressedEvent, OnGridPointerPressed, RoutingStrategies.Tunnel);
        EntriesGrid.SelectionChanged += (_, _) =>
        {
            // A phone shows cards: the hidden table's selection is not what the user picked.
            if (!_syncingSelection && EntriesGrid.IsEffectivelyVisible)
            {
                _viewModel?.SetSelection(EntriesGrid.SelectedItems.OfType<EntryRow>());
            }
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.EntryHighlightRequested -= OnEntryHighlightRequested;
        }

        _viewModel = DataContext as LedgerViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.EntryHighlightRequested += OnEntryHighlightRequested;
        }

        FitChart();
    }

    // A safety net: the shell activates the page it shows; a page that is up to date does nothing.
    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        FitChart();
        if (DataContext is LedgerViewModel viewModel)
        {
            await viewModel.ActivateAsync();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LedgerViewModel.IsChartCollapsed))
        {
            FitChart();
        }
        else if (e.PropertyName == nameof(LedgerViewModel.SelectedCount))
        {
            ShowSelectionInTable();
        }
        else if (e.PropertyName == nameof(LedgerViewModel.Curve))
        {
            // A new line (another period, an entry saved): the readout is read again where the
            // pointer rests, never left on the old line (W-M4, 0.4.0).
            Dispatcher.UIThread.Post(() =>
            {
                if (_pointer is { } point && PlotHost.IsPointerOver)
                {
                    ShowHover(point);
                }
                else
                {
                    HoverLayer.IsVisible = false;
                }
            });
        }
    }

    /// <summary>
    /// Gives the chart the height the page can spare once the entries below it have a few rows: it
    /// shrinks first, and below its smallest folds away, leaving its title and the closing balance.
    /// </summary>
    private void FitChart()
    {
        if (_viewModel is null || Bounds.Height <= 0)
        {
            return;
        }

        // On a phone the chart keeps to its smallest, so the entries have the screen; on its side
        // too. There the page scrolls, so its height never folds the chart away.
        var shell = this.FindAncestorOfType<ShellView>();
        var phone = shell?.Classes.Contains("Narrow") == true || shell?.Classes.Contains("Short") == true;

        var plot = PlotMinHeight;
        var tooShort = false;
        if (!phone)
        {
            var spare = SpareForChart();
            tooShort = spare < PlotMinHeight;
            plot = Math.Clamp(spare, PlotMinHeight, PlotHeight);
        }

        var folded = _viewModel.IsChartCollapsed || tooShort;
        if (plot == _fitted && folded == _fittedFolded && tooShort == _tooShortForChart)
        {
            return;
        }

        (_fitted, _fittedFolded, _tooShortForChart) = (plot, folded, tooShort);
        PlotHost.Height = plot;
        ChartArea.IsVisible = !folded;

        // A chevron that points down when there is something to unfold.
        ChartToggle.Content = new Icon { Data = folded ? Icons.ChevronRight : Icons.ChevronDown, Width = 12, Height = 12 };
        ChartToggle.IsEnabled = !tooShort;
        ToolTip.SetTip(ChartToggle, tooShort
            ? Loc.T("The window is too short to show the chart. Make it taller to see it.")
            : Loc.T("Show or hide the chart"));
    }

    /// <summary>
    /// The height the plot could have: the page, less everything above the entries (the chart's own
    /// area not counted), less the entries' frame and their few rows. Read from the layout as it
    /// stands, so a filter line or a second line of text takes its share.
    /// </summary>
    private double SpareForChart()
    {
        if (PageScroll.Content is not DockPanel frame || frame.Children.Count < 2)
        {
            return PlotHeight;
        }

        var above = 0.0;
        for (var i = 0; i < frame.Children.Count - 1; i++)
        {
            if (frame.Children[i] is { IsVisible: true } child)
            {
                above += child.Bounds.Height + child.Margin.Top + child.Margin.Bottom;
            }
        }

        // The chart's area counts only while it is there; folded, it is already out of the sum.
        var chartArea = ChartArea.IsVisible && PlotHost.Bounds.Height > 0 ? ChartArea.Bounds.Height : 0;
        above -= chartArea;
        var chartFrame = chartArea > 0 ? chartArea - PlotHost.Bounds.Height : ChartAreaFrame;

        var entries = EntriesCardFrame + EntryRows * EntryRowHeight;
        return Bounds.Height - frame.Margin.Top - frame.Margin.Bottom - above - chartFrame - entries;
    }

    /// <summary>A thin marker at the nearest point of the line, with its date and balance.</summary>
    // The running total's options: where the line starts, balance checks and the scale (0.6.1).
    private void OnRunningOptionsClick(object? sender, RoutedEventArgs e) => RunningOptionsPopup.IsOpen = !RunningOptionsPopup.IsOpen;

    private void ShowHover(Point point)
    {
        var (width, height) = (PlotHost.Bounds.Width, PlotHost.Bounds.Height);
        if (_viewModel is null || width <= 0 || _viewModel.HoverAt(point.X / width) is not { } hover)
        {
            HoverLayer.IsVisible = false;
            return;
        }

        var x = hover.X * width;
        var y = PlotInset + hover.Y * Math.Max(height - 2 * PlotInset, 0);
        HoverLayer.IsVisible = true;
        HoverDate.Text = hover.Date;
        HoverBalance.Text = hover.Balance;
        HoverNote.Text = hover.Note;
        HoverNote.IsVisible = hover.Note is not null;

        HoverLine.StartPoint = new Point(x, 0);
        HoverLine.EndPoint = new Point(x, height);
        Canvas.SetLeft(HoverDot, x - 4.5);
        Canvas.SetTop(HoverDot, y - 4.5);

        // The label sits above the point, on whichever side has room.
        HoverLabel.Measure(Size.Infinity);
        var size = HoverLabel.DesiredSize;
        var left = x + 10 + size.Width > width ? x - 10 - size.Width : x + 10;
        var top = Math.Clamp(y - size.Height - 8, 0, Math.Max(0, height - size.Height));
        if (top + size.Height > y - 4 && y + 8 + size.Height <= height)
        {
            top = y + 8;
        }

        Canvas.SetLeft(HoverLabel, Math.Max(0, left));
        Canvas.SetTop(HoverLabel, top);
    }

    /// <summary>A just-saved or restored entry is scrolled into view and picked out for a moment, so the eye finds it.</summary>
    private void OnEntryHighlightRequested(object? sender, EntryRow entry) =>
        Dispatcher.UIThread.Post(() =>
        {
            // A phone: the card is brought into view, the page scrolling to it.
            if (EntryCards.IsEffectivelyVisible)
            {
                EntryCards.ScrollIntoView(entry);
                return;
            }

            EntriesGrid.ScrollIntoView(entry, null);
            EntriesGrid.SelectedItem = entry;
            var row = EntriesGrid.GetVisualDescendants().OfType<DataGridRow>().FirstOrDefault(r => ReferenceEquals(r.DataContext, entry));
            if (row is null)
            {
                return;
            }

            row.Classes.Set("Glow", true);
            DispatcherTimer.RunOnce(() => row.Classes.Set("Glow", false), Motion.Enabled ? GlowTime : GlowTime / 2);
        }, DispatcherPriority.Loaded);

    // Double-clicking a row opens it; a double-click on one of its buttons is that button's.
    private void EntriesGrid_DoubleTapped(object? sender, TappedEventArgs e)
    {
        // In select mode a click picks a row; two quick ones are not an "open".
        if (_viewModel is null || _viewModel.IsSelecting || e.Source is not Control source || source.FindAncestorOfType<Button>(true) is not null)
        {
            return;
        }

        if (source.FindAncestorOfType<DataGridRow>(true)?.DataContext is EntryRow row)
        {
            _viewModel.EditEntryCommand.Execute(row);
        }
    }

    // A phone: tapping an entry's card opens it, as a double-click opens a row of the table; in
    // select mode it picks the card instead.
    private void EntryCard_Tapped(object? sender, TappedEventArgs e)
    {
        if (_viewModel is not null && sender is Control { DataContext: EntryRow row } && e.Source is not Button
            && (e.Source as Control)?.FindAncestorOfType<Button>() is null)
        {
            if (_viewModel.IsSelecting)
            {
                _viewModel.ToggleSelected(row);
            }
            else
            {
                _viewModel.EditEntryCommand.Execute(row);
            }
        }
    }

    /// <summary>
    /// Select all, Done or a reload changed what is picked: the table shows the same. (Its own
    /// clicks are reported the other way, through SelectionChanged.)
    /// </summary>
    private void ShowSelectionInTable()
    {
        if (_viewModel is null || _syncingSelection)
        {
            return;
        }

        var picked = _viewModel.Entries.Where(r => r.IsSelected).ToList();
        var shown = EntriesGrid.SelectedItems.OfType<EntryRow>().ToList();
        if (picked.Count == shown.Count && picked.All(shown.Contains))
        {
            return;
        }

        _syncingSelection = true;
        try
        {
            EntriesGrid.SelectedItems.Clear();
            foreach (var row in picked)
            {
                EntriesGrid.SelectedItems.Add(row);
            }
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    /// <summary>
    /// In select mode a plain click on a row picks it or puts it back, as Ctrl-click does, so
    /// several can be picked without holding a key. Shift-click still picks a run; the row's
    /// buttons and links still work.
    /// </summary>
    private void OnGridPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_viewModel is not { IsSelecting: true } || e.KeyModifiers != KeyModifiers.None
            || !e.GetCurrentPoint(EntriesGrid).Properties.IsLeftButtonPressed
            || e.Source is not Control source || source.FindAncestorOfType<Button>(true) is not null
            || source.FindAncestorOfType<DataGridRow>(true)?.DataContext is not EntryRow row)
        {
            return;
        }

        if (EntriesGrid.SelectedItems.Contains(row))
        {
            EntriesGrid.SelectedItems.Remove(row);
        }
        else
        {
            EntriesGrid.SelectedItems.Add(row);
        }

        e.Handled = true;
    }

    /// <summary>The table is one stop for Tab, and the arrows move within it: Enter opens the row the keyboard is on, Delete removes it (with Undo).</summary>
    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is null || EntriesGrid.SelectedItem is not EntryRow entry)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            _viewModel.EditEntryCommand.Execute(entry);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            _viewModel.DeleteEntryCommand.Execute(entry);
            e.Handled = true;
        }
    }
}
