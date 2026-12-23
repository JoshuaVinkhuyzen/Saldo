using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Saldo.Presentation.Localization;
using Saldo.Presentation.ViewModels;
using Saldo.UI.Controls;
using Saldo.UI.Converters;

namespace Saldo.UI.Views;

public partial class AnalyticsView : UserControl
{
    /// <summary>
    /// Set to "grid" to draw the pivot with Avalonia's DataGrid instead of <see cref="PivotTable"/>,
    /// for the speed test's like-for-like comparison with WPF's DataGrid. Not for users.
    /// </summary>
    public const string PivotVariable = "SALDO_PIVOT";

    /// <summary>
    /// Where the page was scrolled, down and sideways, kept beyond the view: a page's view is made
    /// anew each time it is shown, and coming back from a drill-through must find the pivot's
    /// columns where they were (A-M5, 0.4.0). Pixels, so kept here rather than in the view model.
    /// </summary>
    private static double _keptPageOffset;
    private static double _keptPivotOffset;

    private readonly bool _useGrid = string.Equals(Environment.GetEnvironmentVariable(PivotVariable), "grid", StringComparison.OrdinalIgnoreCase);
    private AnalyticsViewModel? _viewModel;
    private bool _syncing;
    private bool _restoring = true;

    public AnalyticsView()
    {
        InitializeComponent();

        if (_useGrid)
        {
            Pivot.IsVisible = false;
            Pivot.ViewModel = null;
            PivotGrid.IsVisible = true;
        }

        PageScroller.ScrollChanged += (_, _) =>
        {
            PinHeader();
            if (!_restoring)
            {
                _keptPageOffset = PageScroller.Offset.Y;
            }
        };
        Pivot.PropertyChanged += (_, e) =>
        {
            if (e.Property == PivotTable.HorizontalOffsetProperty && !_restoring)
            {
                _keptPivotOffset = Pivot.HorizontalOffset;
            }

            if (e.Property == PivotTable.ScrollableWidthProperty || e.Property == PivotTable.ScrollViewportProperty
                || e.Property == PivotTable.FrozenWidthProperty || e.Property == PivotTable.HorizontalOffsetProperty
                || e.Property == PivotTable.IsCompactProperty)
            {
                SyncTopScroll();
            }
        };
        TopScroll.ValueChanged += (_, e) =>
        {
            if (!_syncing)
            {
                Pivot.HorizontalOffset = e.NewValue;
            }
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.PivotReloaded -= OnPivotReloaded;
        }

        _viewModel = DataContext as AnalyticsViewModel;
        if (_viewModel is null)
        {
            return;
        }

        if (_useGrid)
        {
            Pivot.ViewModel = null;
            _viewModel.PivotReloaded += OnPivotReloaded;
            BuildGridColumns();
        }
    }

    // A safety net: the shell activates the page it shows; a page that is up to date does nothing.
    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);

        // Once the page is laid out with the data it already has: back to where it was.
        Dispatcher.UIThread.Post(RestoreScroll, DispatcherPriority.Background);
        if (DataContext is AnalyticsViewModel viewModel)
        {
            await viewModel.ActivateAsync();
        }
    }

    private void RestoreScroll()
    {
        PageScroller.Offset = PageScroller.Offset.WithY(_keptPageOffset);
        Pivot.HorizontalOffset = _keptPivotOffset;
        _restoring = false;
    }

    private void OnPivotReloaded(object? sender, EventArgs e) => BuildGridColumns();

    /// <summary>The scroll bar above the table, in step with the table's own sideways scroll; and the note on whole numbers.</summary>
    private void SyncTopScroll()
    {
        _syncing = true;
        try
        {
            var canScroll = Pivot.ScrollableWidth > 0.5;
            TopScroll.IsVisible = canScroll;
            if (canScroll)
            {
                // It spans the part that moves: to the right of the frozen columns.
                TopScroll.Margin = new Thickness(Pivot.FrozenWidth, 0, 0, 4);
                TopScroll.Maximum = Pivot.ScrollableWidth;
                TopScroll.ViewportSize = Pivot.ScrollViewport;
                TopScroll.LargeChange = Pivot.ScrollViewport;
                TopScroll.SmallChange = 40;
                TopScroll.Value = Pivot.HorizontalOffset;
            }

            CompactNote.IsVisible = Pivot.IsCompact;
            if (Pivot.IsCompact)
            {
                CompactNote.Text = Loc.F("Rounded to whole {0}, to fit. Point at a figure for the exact amount.", Formatting.UiFormat.Current.Settings.CurrencySymbol);
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>
    /// Sticky headers, kept inside the pivot card: once the table's top scrolls above the page's
    /// viewport, the header row moves down by as much, so it stays at the top edge.
    /// </summary>
    private void PinHeader()
    {
        if (!Pivot.IsVisible)
        {
            return;
        }

        var top = Pivot.TranslatePoint(default, PageScroller)?.Y ?? 0;
        Pivot.PinHeader(-top);
    }

    // ---- the DataGrid variant, for the speed test only ---------------------------------------------

    /// <summary>
    /// Builds the DataGrid's columns as the WPF view does: a name column, then one per period and a
    /// Total. Weeks scroll sideways with whole numbers; anything else shares the width in full.
    /// </summary>
    private void BuildGridColumns()
    {
        if (_viewModel is null)
        {
            return;
        }

        var count = _viewModel.ColumnHeaders.Count;
        var scrolls = count > 13;
        var compact = count > 6;
        var part = compact ? "Compact" : "Full";

        PivotGrid.Columns.Clear();
        PivotGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = Loc.T("CATEGORY"),
            Width = new DataGridLength(200),
            CellTemplate = new FuncDataTemplate<PivotRowViewModel>((row, _) =>
            {
                var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = row?.IsChild == true ? new Thickness(26, 0, 0, 0) : default };
                var arrow = new Button { Classes = { "Chevron" }, IsVisible = row?.HasChildren == true, Content = new Icon { Data = row?.IsExpanded == true ? Icons.ChevronDown : Icons.ChevronRight, Width = 11, Height = 11 } };
                arrow.Click += (_, _) =>
                {
                    if (row is not null)
                    {
                        _viewModel.ToggleRowCommand.Execute(row);
                    }
                };
                panel.Children.Add(arrow);
                panel.Children.Add(new Ellipse
                {
                    Width = 9,
                    Height = 9,
                    Margin = new Thickness(2, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Fill = ColorBrushConverter.For(row?.Color),
                });
                panel.Children.Add(new TextBlock { Text = row?.Name, VerticalAlignment = VerticalAlignment.Center, FontSize = 14 });
                return panel;
            }),
        });

        var total = new DataGridTextColumn
        {
            Header = Loc.T("TOTAL"),
            Width = new DataGridLength(110),
            Binding = new ReflectionBinding($"Total.{part}"),
            FontWeight = FontWeight.SemiBold,
        };
        if (scrolls)
        {
            PivotGrid.Columns.Add(total);
        }

        for (var i = 0; i < count; i++)
        {
            PivotGrid.Columns.Add(new DataGridTextColumn
            {
                Header = _viewModel.ColumnHeaders[i],
                Width = scrolls ? new DataGridLength(70) : new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = 70,
                Binding = new ReflectionBinding($"Cells[{i}].{part}"),
            });
        }

        if (!scrolls)
        {
            PivotGrid.Columns.Add(total);
        }

        PivotGrid.FrozenColumnCount = scrolls ? 2 : 1;
    }
}
