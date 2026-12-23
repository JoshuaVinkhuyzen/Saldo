using System.Collections.Specialized;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Saldo.Presentation.Localization;
using Saldo.Presentation.ViewModels;
using Saldo.UI.Converters;

namespace Saldo.UI.Controls;

/// <summary>
/// The Analytics pivot — categories down, periods across — drawn by hand rather than built from a
/// DataGrid. A year of weeks with every category open is some three thousand cells; as a WPF
/// DataGrid that cost about a millisecond a cell (known problem 7). Drawn, a cell costs its text.
/// <para>
/// It does what the grid did: the columns fit the width they have, in three steps (every amount
/// in full; whole money ("€ 1.235"), the full amount in a tooltip; and, when even
/// that is too wide, a sideways scroll with the names and the Total frozen at the left). The
/// header row can be pinned to the top of the page while the rows scroll past
/// (<see cref="PinHeader"/>). The arrow opens a category; a double-click on a figure shows the
/// entries behind it.
/// </para>
/// <para>
/// It is three layers — header, rows, totals — so pinning the header moves one layer and redraws
/// nothing. A layer only draws the columns in view, and keeps each text it has shaped until the
/// data or the colours change.
/// </para>
/// </summary>
public sealed partial class PivotTable : Control
{
    public const double RowHeight = 34;
    public const double HeaderHeight = 34;
    public const double FooterHeight = 36;

    private const double NameFontSize = 14;
    private const double FigureFontSize = 12.5;
    private const double HeaderFontSize = 11;
    private const double ChildIndent = 26;
    private const double MinCategoryWidth = 140;
    private const double CellPadding = 8;

    // A cell's padding left and right, and a little air so figures never touch.
    private const double CellChrome = CellPadding + CellPadding + 6;

    // Whole money is the form for tight space, and carries its symbol since 0.4.0: its figures sit
    // a little closer, but never touch (12 was tried, and read as one run of figures).
    private const double CompactChrome = 16;

    // Arrow 24, colour dot 2+9+8, cell padding 8+8, and a little air.
    private const double NameChrome = 24 + 19 + 16 + 10;

    // A phone: the narrowest the names get, long ones ending in "…", so two periods are in view.
    private const double NarrowNameWidth = 120;
    private const int PeriodsInView = 2;

    public static readonly StyledProperty<AnalyticsViewModel?> ViewModelProperty =
        AvaloniaProperty.Register<PivotTable, AnalyticsViewModel?>(nameof(ViewModel));

    public static readonly StyledProperty<double> HorizontalOffsetProperty =
        AvaloniaProperty.Register<PivotTable, double>(nameof(HorizontalOffset), coerce: (o, v) => ((PivotTable)o).CoerceOffset(v));

    public static readonly DirectProperty<PivotTable, double> ScrollableWidthProperty =
        AvaloniaProperty.RegisterDirect<PivotTable, double>(nameof(ScrollableWidth), o => o.ScrollableWidth);

    public static readonly DirectProperty<PivotTable, double> ScrollViewportProperty =
        AvaloniaProperty.RegisterDirect<PivotTable, double>(nameof(ScrollViewport), o => o.ScrollViewport);

    public static readonly DirectProperty<PivotTable, double> FrozenWidthProperty =
        AvaloniaProperty.RegisterDirect<PivotTable, double>(nameof(FrozenWidth), o => o.FrozenWidth);

    public static readonly DirectProperty<PivotTable, bool> IsCompactProperty =
        AvaloniaProperty.RegisterDirect<PivotTable, bool>(nameof(IsCompact), o => o.IsCompact);

    public static readonly StyledProperty<IBrush?> InkBrushProperty = AvaloniaProperty.Register<PivotTable, IBrush?>(nameof(InkBrush));
    public static readonly StyledProperty<IBrush?> MutedBrushProperty = AvaloniaProperty.Register<PivotTable, IBrush?>(nameof(MutedBrush));
    public static readonly StyledProperty<IBrush?> IncomeBrushProperty = AvaloniaProperty.Register<PivotTable, IBrush?>(nameof(IncomeBrush));
    public static readonly StyledProperty<IBrush?> LineBrushProperty = AvaloniaProperty.Register<PivotTable, IBrush?>(nameof(LineBrush));
    public static readonly StyledProperty<IBrush?> LineStrongBrushProperty = AvaloniaProperty.Register<PivotTable, IBrush?>(nameof(LineStrongBrush));
    public static readonly StyledProperty<IBrush?> HoverBrushProperty = AvaloniaProperty.Register<PivotTable, IBrush?>(nameof(HoverBrush));
    public static readonly StyledProperty<IBrush?> SurfaceBrushProperty = AvaloniaProperty.Register<PivotTable, IBrush?>(nameof(SurfaceBrush));

    private readonly Layer _header;
    private readonly Layer _body;
    private readonly Layer _footer;
    private readonly TranslateTransform _pin = new();
    private readonly Dictionary<(string Text, TextKind Kind), FormattedText> _texts = [];

    private AnalyticsViewModel? _subscribed;
    private IReadOnlyList<PivotRowViewModel> _rows = [];
    private int _columns;
    private double _nameWidth = MinCategoryWidth;
    private double _cellWidth = 78;
    private double _totalWidth = 110;
    private double _scrollableWidth;
    private double _scrollViewport;
    private double _frozenWidth;
    private bool _compact;
    private bool _scrolls;
    private bool _totalFrozen = true;
    private int _hoverRow = -1;

    static PivotTable()
    {
        AffectsMeasure<PivotTable>(ViewModelProperty);
        ViewModelProperty.Changed.AddClassHandler<PivotTable>((table, _) => table.Subscribe());
        HorizontalOffsetProperty.Changed.AddClassHandler<PivotTable>((table, _) => table.Redraw());

        foreach (var brush in new[] { InkBrushProperty, MutedBrushProperty, IncomeBrushProperty, LineBrushProperty, LineStrongBrushProperty, HoverBrushProperty, SurfaceBrushProperty })
        {
            brush.Changed.AddClassHandler<PivotTable>((table, _) =>
            {
                // A shaped text carries its colour: a new theme means shaping again.
                table._texts.Clear();
                table.Redraw();
            });
        }
    }

    public PivotTable()
    {
        _body = new Layer(this, Part.Body);
        _footer = new Layer(this, Part.Footer);
        _header = new Layer(this, Part.Header) { RenderTransform = _pin, ZIndex = 1 };
        VisualChildren.Add(_body);
        VisualChildren.Add(_footer);
        VisualChildren.Add(_header);
        ClipToBounds = false;
        ListenForSwipes();
    }

    private enum Part
    {
        Header,
        Body,
        Footer,
    }

    private enum TextKind
    {
        Name,
        Figure,
        FigureIn,
        Bold,
        BoldIn,
        Header,
    }

    /// <summary>The page whose pivot this draws.</summary>
    public AnalyticsViewModel? ViewModel
    {
        get => GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>How far the periods are scrolled sideways, when they do not fit.</summary>
    public double HorizontalOffset
    {
        get => GetValue(HorizontalOffsetProperty);
        set => SetValue(HorizontalOffsetProperty, value);
    }

    /// <summary>How far the periods can scroll sideways: zero when they fit.</summary>
    public double ScrollableWidth
    {
        get => _scrollableWidth;
        private set => SetAndRaise(ScrollableWidthProperty, ref _scrollableWidth, value);
    }

    /// <summary>How wide the part that scrolls is on screen.</summary>
    public double ScrollViewport
    {
        get => _scrollViewport;
        private set => SetAndRaise(ScrollViewportProperty, ref _scrollViewport, value);
    }

    /// <summary>How wide the columns that never scroll are: the names, and when scrolling the Total.</summary>
    public double FrozenWidth
    {
        get => _frozenWidth;
        private set => SetAndRaise(FrozenWidthProperty, ref _frozenWidth, value);
    }

    /// <summary>True when the figures are whole numbers, to fit.</summary>
    public bool IsCompact
    {
        get => _compact;
        private set => SetAndRaise(IsCompactProperty, ref _compact, value);
    }

    public IBrush? InkBrush { get => GetValue(InkBrushProperty); set => SetValue(InkBrushProperty, value); }

    public IBrush? MutedBrush { get => GetValue(MutedBrushProperty); set => SetValue(MutedBrushProperty, value); }

    public IBrush? IncomeBrush { get => GetValue(IncomeBrushProperty); set => SetValue(IncomeBrushProperty, value); }

    public IBrush? LineBrush { get => GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }

    public IBrush? LineStrongBrush { get => GetValue(LineStrongBrushProperty); set => SetValue(LineStrongBrushProperty, value); }

    public IBrush? HoverBrush { get => GetValue(HoverBrushProperty); set => SetValue(HoverBrushProperty, value); }

    public IBrush? SurfaceBrush { get => GetValue(SurfaceBrushProperty); set => SetValue(SurfaceBrushProperty, value); }

    /// <summary>The header row's distance down from the table's top, to keep it in sight while the page scrolls: nothing moves but the header.</summary>
    public void PinHeader(double offset)
    {
        var limit = Math.Max(_rows.Count * RowHeight - RowHeight, 0);
        _pin.Y = Math.Clamp(offset, 0, limit);
    }

    private void Subscribe()
    {
        if (_subscribed is not null)
        {
            _subscribed.PivotReloaded -= OnReloaded;
            _subscribed.FlatRows.CollectionChanged -= OnRowsChanged;
        }

        _subscribed = ViewModel;
        if (_subscribed is not null)
        {
            _subscribed.PivotReloaded += OnReloaded;
            _subscribed.FlatRows.CollectionChanged += OnRowsChanged;
        }

        OnReloaded(null, EventArgs.Empty);
    }

    private void OnReloaded(object? sender, EventArgs e)
    {
        _texts.Clear();
        _hoverRow = -1;
        InvalidateMeasure();
        Redraw();
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _hoverRow = -1;
        InvalidateMeasure();
        Redraw();
    }

    private void Redraw()
    {
        _header.InvalidateVisual();
        _body.InvalidateVisual();
        _footer.InvalidateVisual();
    }

    // ---- layout ------------------------------------------------------------------------------------

    protected override Size MeasureOverride(Size availableSize)
    {
        var viewModel = ViewModel;
        _rows = viewModel?.FlatRows.ToList() ?? [];
        _columns = viewModel?.ColumnHeaders.Count ?? 0;

        var width = double.IsInfinity(availableSize.Width) ? 900 : availableSize.Width;
        Fit(width);

        var bodyHeight = _rows.Count * RowHeight;
        _header.Measure(new Size(width, HeaderHeight));
        _body.Measure(new Size(width, bodyHeight));
        _footer.Measure(new Size(width, FooterHeight));
        return new Size(width, HeaderHeight + bodyHeight + (_rows.Count > 0 ? FooterHeight : 0));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var bodyHeight = _rows.Count * RowHeight;
        _header.Arrange(new Rect(0, 0, finalSize.Width, HeaderHeight));
        _body.Arrange(new Rect(0, HeaderHeight, finalSize.Width, bodyHeight));
        _footer.Arrange(new Rect(0, HeaderHeight + bodyHeight, finalSize.Width, _rows.Count > 0 ? FooterHeight : 0));
        return finalSize;
    }

    /// <summary>
    /// Works out how the table fits the width it has, in three steps: every amount in full; if that
    /// is too wide, whole money ("€ 1.235"); and if even that is too wide — weeks
    /// — a sideways scroll, with the Total beside the names and frozen there.
    /// </summary>
    private void Fit(double available)
    {
        _nameWidth = MeasureNames();
        if (ViewModel is not { } viewModel || _columns == 0)
        {
            (_cellWidth, _totalWidth) = (78, 110);
            IsCompact = false;
            _scrolls = false;
            UpdateScrolling(available);
            return;
        }

        var all = viewModel.Rows.Concat(viewModel.Rows.SelectMany(r => r.Children)).ToList();
        var header = Widest(viewModel.ColumnHeaders, TextKind.Header);
        var totalHeader = Widest([Loc.T("TOTAL")], TextKind.Header);

        (double Cell, double Total) Needs(Func<PivotCell, string> text, double chrome) => (
            Math.Max(header, Widest(all.SelectMany(r => r.Cells).Concat(viewModel.ColumnTotals).Select(text), TextKind.Bold)) + chrome,
            Math.Max(totalHeader, Widest(all.Select(r => r.Total).Append(viewModel.GrandTotalCell).Select(text), TextKind.Bold)) + chrome);

        var full = Needs(c => c.Full, CellChrome);
        if (_nameWidth + _columns * full.Cell + full.Total <= available)
        {
            IsCompact = false;
            _scrolls = false;
            (_cellWidth, _totalWidth) = (full.Cell, full.Total);
        }
        else
        {
            var compact = Needs(c => c.Compact, CompactChrome);
            IsCompact = true;
            _scrolls = _nameWidth + _columns * compact.Cell + compact.Total > available;
            (_cellWidth, _totalWidth) = (compact.Cell, compact.Total);
        }

        // Columns that fit share the width that is left over.
        if (!_scrolls)
        {
            _cellWidth = Math.Max(_cellWidth, (available - _nameWidth - _totalWidth) / _columns);
        }

        // A phone (A-M5, 0.4.0): with the Total frozen beside the names there was room for one
        // period, or none at 360 wide. There the Total scrolls with the periods, after the last,
        // and long names give way, so at least two periods are in view.
        _totalFrozen = !_scrolls || available - _nameWidth - _totalWidth >= PeriodsInView * _cellWidth;
        if (!_totalFrozen)
        {
            _nameWidth = Math.Max(Math.Min(_nameWidth, available - PeriodsInView * _cellWidth), NarrowNameWidth);
        }

        UpdateScrolling(available);
    }

    private void UpdateScrolling(double available)
    {
        FrozenWidth = _scrolls && _totalFrozen ? _nameWidth + _totalWidth : _nameWidth;
        ScrollViewport = Math.Max(available - FrozenWidth, 1);
        var moving = _columns * _cellWidth + (_totalFrozen ? 0 : _totalWidth);
        ScrollableWidth = _scrolls ? Math.Max(moving - ScrollViewport, 0) : 0;
        SetCurrentValue(HorizontalOffsetProperty, CoerceOffset(HorizontalOffset));
    }

    private double CoerceOffset(double value) => Math.Clamp(value, 0, Math.Max(_scrollableWidth, 0));

    /// <summary>Wide enough for the longest category or subcategory name, whatever the columns are.</summary>
    private double MeasureNames()
    {
        if (ViewModel is not { } viewModel)
        {
            return MinCategoryWidth;
        }

        double widest = 0;
        foreach (var row in viewModel.Rows)
        {
            widest = Math.Max(widest, Text(row.Name, TextKind.Name).WidthIncludingTrailingWhitespace);
            foreach (var child in row.Children)
            {
                widest = Math.Max(widest, ChildIndent + Text(child.Name, TextKind.Name).WidthIncludingTrailingWhitespace);
            }
        }

        return Math.Max(MinCategoryWidth, Math.Ceiling(widest + NameChrome));
    }

    /// <summary>The width of the widest of some texts. Only the longest few are measured: figures are all of one width per digit.</summary>
    private double Widest(IEnumerable<string> texts, TextKind kind)
    {
        var longest = texts.Where(t => t.Length > 0).Distinct().OrderByDescending(t => t.Length).Take(4).ToList();
        return longest.Count == 0 ? 0 : Math.Ceiling(longest.Max(t => Text(t, kind).WidthIncludingTrailingWhitespace));
    }

    // ---- columns -----------------------------------------------------------------------------------

    /// <summary>Where a period's column starts, before any scrolling.</summary>
    private double ColumnLeft(int index) => _scrolls
        ? FrozenWidth + index * _cellWidth - HorizontalOffset
        : _nameWidth + index * _cellWidth;

    private double TotalLeft => !_scrolls ? _nameWidth + _columns * _cellWidth
        : _totalFrozen ? _nameWidth
        : FrozenWidth + _columns * _cellWidth - HorizontalOffset;

    /// <summary>Whether the Total scrolls with the periods (a phone), and so is drawn among them.</summary>
    private bool TotalScrolls => _scrolls && !_totalFrozen;

    /// <summary>Which column a point falls in: -1 for the names, <c>null</c> for the Total, a period's index, or -2 for none.</summary>
    private int? ColumnAt(double x)
    {
        if (x < _nameWidth)
        {
            return -1;
        }

        if (x >= TotalLeft && x < TotalLeft + _totalWidth && (!TotalScrolls || x >= FrozenWidth))
        {
            return null;
        }

        for (var i = 0; i < _columns; i++)
        {
            var left = ColumnLeft(i);
            if (x >= left && x < left + _cellWidth && (!_scrolls || x >= FrozenWidth))
            {
                return i;
            }
        }

        return -2;
    }

    // ---- drawing -----------------------------------------------------------------------------------

    private FormattedText Text(string text, TextKind kind)
    {
        if (_texts.TryGetValue((text, kind), out var shaped))
        {
            return shaped;
        }

        var family = this.TryFindResource("UiFont", out var found) && found is FontFamily f ? f : FontFamily.Default;
        var (size, weight, brush) = kind switch
        {
            TextKind.Name => (NameFontSize, FontWeight.Normal, InkBrush),
            TextKind.Figure => (FigureFontSize, FontWeight.Normal, InkBrush),
            TextKind.FigureIn => (FigureFontSize, FontWeight.Normal, IncomeBrush),
            TextKind.Bold => (FigureFontSize, FontWeight.SemiBold, InkBrush),
            TextKind.BoldIn => (FigureFontSize, FontWeight.SemiBold, IncomeBrush),
            _ => (HeaderFontSize, FontWeight.SemiBold, MutedBrush),
        };


        shaped = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(family, FontStyle.Normal, weight), size, brush ?? Brushes.Gray);
        if (kind is TextKind.Figure or TextKind.FigureIn or TextKind.Bold or TextKind.BoldIn)
        {
            shaped.SetFontFeatures(new FontFeatureCollection { FontFeature.Parse("+tnum") });
        }

        _texts[(text, kind)] = shaped;
        return shaped;
    }

    /// <summary>A name as wide as it may be: whole when it fits, else ending in "…" (names narrowed on a phone).</summary>
    private FormattedText NameText(string text, double width)
    {
        var whole = Text(text, TextKind.Name);
        if (whole.WidthIncludingTrailingWhitespace <= width || width <= 0)
        {
            return whole;
        }

        var key = (text + "" + Math.Round(width).ToString(CultureInfo.InvariantCulture), TextKind.Name);
        if (!_texts.TryGetValue(key, out var trimmed))
        {
            var family = this.TryFindResource("UiFont", out var found) && found is FontFamily f ? f : FontFamily.Default;
            trimmed = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(family), NameFontSize, InkBrush ?? Brushes.Gray)
            {
                MaxTextWidth = Math.Round(width),
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
            _texts[key] = trimmed;
        }

        return trimmed;
    }

    /// <summary>A figure centred in its cell.</summary>
    private void DrawFigure(DrawingContext context, string text, bool positive, bool bold, double left, double width, double top, double height)
    {
        if (text.Length == 0)
        {
            return;
        }

        var shaped = Text(text, (bold, positive) switch
        {
            (true, true) => TextKind.BoldIn,
            (true, false) => TextKind.Bold,
            (false, true) => TextKind.FigureIn,
            _ => TextKind.Figure,
        });
        context.DrawText(shaped, new Point(Math.Round(left + (width - shaped.Width) / 2), Math.Round(top + (height - shaped.Height) / 2)));
    }

    private void DrawCentred(DrawingContext context, FormattedText shaped, double left, double width, double top, double height) =>
        context.DrawText(shaped, new Point(Math.Round(left + (width - shaped.Width) / 2), Math.Round(top + (height - shaped.Height) / 2)));

    /// <summary>Draws one row's cells — periods, then the Total — at <paramref name="top"/>; the names are drawn by the caller.</summary>
    private void DrawFigures(DrawingContext context, double width, double top, double height, Func<int, PivotCell> cell, PivotCell total, bool bold)
    {
        var first = _scrolls ? Math.Max(0, (int)(HorizontalOffset / _cellWidth)) : 0;
        using (context.PushClip(new Rect(FrozenWidth, top, Math.Max(width - FrozenWidth, 0), height)))
        {
            for (var i = first; i < _columns; i++)
            {
                var left = ColumnLeft(i);
                if (left > width)
                {
                    break;
                }

                var value = cell(i);
                DrawFigure(context, _compact ? value.Compact : value.Full, value.IsPositive, bold, left, _cellWidth, top, height);
            }

            if (TotalScrolls)
            {
                DrawFigure(context, _compact ? total.Compact : total.Full, total.IsPositive, bold: true, TotalLeft, _totalWidth, top, height);
            }
        }

        if (!TotalScrolls)
        {
            DrawFigure(context, _compact ? total.Compact : total.Full, total.IsPositive, bold: true, TotalLeft, _totalWidth, top, height);
        }
    }

    private void RenderHeader(DrawingContext context, Size size)
    {
        // Opaque: it is pinned over the rows while the page scrolls.
        if (SurfaceBrush is { } surface)
        {
            context.FillRectangle(surface, new Rect(size));
        }

        if (LineStrongBrush is { } line)
        {
            context.FillRectangle(line, new Rect(0, size.Height - 1, size.Width, 1));
        }

        var name = Text(Loc.T("CATEGORY"), TextKind.Header);
        context.DrawText(name, new Point(CellPadding, Math.Round((size.Height - name.Height) / 2)));

        if (ViewModel is not { } viewModel)
        {
            return;
        }

        var first = _scrolls ? Math.Max(0, (int)(HorizontalOffset / _cellWidth)) : 0;
        using (context.PushClip(new Rect(FrozenWidth, 0, Math.Max(size.Width - FrozenWidth, 0), size.Height)))
        {
            for (var i = first; i < _columns && i < viewModel.ColumnHeaders.Count; i++)
            {
                var left = ColumnLeft(i);
                if (left > size.Width)
                {
                    break;
                }

                DrawCentred(context, Text(viewModel.ColumnHeaders[i], TextKind.Header), left, _cellWidth, 0, size.Height);
            }

            if (TotalScrolls)
            {
                DrawCentred(context, Text(Loc.T("TOTAL"), TextKind.Header), TotalLeft, _totalWidth, 0, size.Height);
            }
        }

        if (!TotalScrolls)
        {
            DrawCentred(context, Text(Loc.T("TOTAL"), TextKind.Header), TotalLeft, _totalWidth, 0, size.Height);
        }
    }

    private void RenderBody(DrawingContext context, Size size)
    {
        // The whole area takes the pointer, not just the ink.
        context.FillRectangle(Brushes.Transparent, new Rect(size));
        var dot = 9.0;

        for (var r = 0; r < _rows.Count; r++)
        {
            var row = _rows[r];
            var top = r * RowHeight;

            if (r == _hoverRow && HoverBrush is { } hover)
            {
                context.FillRectangle(hover, new Rect(0, top, size.Width, RowHeight));
            }

            if (LineBrush is { } line)
            {
                context.FillRectangle(line, new Rect(0, top + RowHeight - 1, size.Width, 1));
            }

            // The names: arrow, colour dot, name. A row without subcategories keeps the arrow's
            // place, so every category's dot and name line up.
            var x = CellPadding + (row.IsChild ? ChildIndent : 0);
            if (row.HasChildren && MutedBrush is { } arrowBrush)
            {
                // The arrow: an icon 11 px square, centred in its 22 px place.
                const double arrow = 11;
                var at = Matrix.CreateScale(arrow / 24, arrow / 24) * Matrix.CreateTranslation(x + (22 - arrow) / 2, top + (RowHeight - arrow) / 2);
                using (context.PushTransform(at))
                {
                    context.DrawGeometry(null, new Pen(arrowBrush, 2.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round),
                        row.IsExpanded ? Icons.ChevronDown : Icons.ChevronRight);
                }
            }

            x += 24 + 2;
            context.DrawEllipse(ColorBrushConverter.For(row.Color), null, new Point(x + dot / 2, top + RowHeight / 2), dot / 2, dot / 2);
            x += dot + 8;

            var name = NameText(row.Name, _nameWidth - 4 - CellPadding - x);
            using (context.PushClip(new Rect(0, top, _nameWidth - 4, RowHeight)))
            {
                context.DrawText(name, new Point(x, Math.Round(top + (RowHeight - name.Height) / 2)));
            }

            DrawFigures(context, size.Width, top, RowHeight, i => i < row.Cells.Count ? row.Cells[i] : PivotCell.Empty, row.Total, bold: false);
        }
    }

    private void RenderFooter(DrawingContext context, Size size)
    {
        if (_rows.Count == 0 || ViewModel is not { } viewModel)
        {
            return;
        }

        if (LineStrongBrush is { } line)
        {
            context.FillRectangle(line, new Rect(0, 0, size.Width, 1));
        }

        var label = Text(Loc.T("Total"), TextKind.Bold);
        context.DrawText(label, new Point(CellPadding, Math.Round((size.Height - label.Height) / 2)));
        DrawFigures(context, size.Width, 0, size.Height, i => i < viewModel.ColumnTotals.Count ? viewModel.ColumnTotals[i] : PivotCell.Empty, viewModel.GrandTotalCell, bold: true);
    }

    // ---- the pointer -------------------------------------------------------------------------------

    private void OnBodyMoved(Point point)
    {
        var row = point.Y >= 0 ? (int)(point.Y / RowHeight) : -1;
        if (row >= _rows.Count)
        {
            row = -1;
        }

        if (row != _hoverRow)
        {
            _hoverRow = row;
            _body.InvalidateVisual();
        }

        // Whole numbers: the exact amount in a tooltip.
        string? tip = null;
        if (_compact && row >= 0 && ColumnAt(point.X) is var column && column != -1 && column != -2)
        {
            var cell = column is { } index ? (index < _rows[row].Cells.Count ? _rows[row].Cells[index] : null) : _rows[row].Total;
            tip = cell?.Exact;
        }

        if (!Equals(ToolTip.GetTip(_body), tip))
        {
            ToolTip.SetTip(_body, tip);
        }
    }

    /// <summary>The totals row: the exact amount in a tooltip too, as on the rows above it.</summary>
    private void OnFooterMoved(Point point)
    {
        string? tip = null;
        if (_compact && ViewModel is { } viewModel && ColumnAt(point.X) is var column && column != -1 && column != -2)
        {
            var cell = column is { } index ? (index < viewModel.ColumnTotals.Count ? viewModel.ColumnTotals[index] : null) : viewModel.GrandTotalCell;
            tip = cell?.Exact;
        }

        if (!Equals(ToolTip.GetTip(_footer), tip))
        {
            ToolTip.SetTip(_footer, tip);
        }
    }

    private void OnBodyExited()
    {
        _hoverRow = -1;
        ToolTip.SetTip(_body, null);
        _body.InvalidateVisual();
    }

    private bool IsOnArrow(Point point, PivotRowViewModel row)
    {
        var left = CellPadding + (row.IsChild ? ChildIndent : 0);
        return row.HasChildren && point.X >= left - 4 && point.X < left + 26;
    }

    private PivotRowViewModel? RowAt(Point point)
    {
        var index = point.Y >= 0 ? (int)(point.Y / RowHeight) : -1;
        return index >= 0 && index < _rows.Count ? _rows[index] : null;
    }

    private void OnBodyPressed(PointerPressedEventArgs e)
    {
        var point = e.GetPosition(_body);
        if (e.GetCurrentPoint(_body).Properties.IsLeftButtonPressed && RowAt(point) is { } row && IsOnArrow(point, row))
        {
            ViewModel?.ToggleRowCommand.Execute(row);
            e.Handled = true;
        }
    }

    private void OnBodyDoubleTapped(TappedEventArgs e)
    {
        var point = e.GetPosition(_body);
        if (ViewModel is not { } viewModel || RowAt(point) is not { } row || IsOnArrow(point, row))
        {
            // The arrow has already toggled the row twice by itself.
            return;
        }

        switch (ColumnAt(point.X))
        {
            case -1:
                // Double-clicking a name opens the category: it is the obvious gesture there.
                if (row.HasChildren)
                {
                    viewModel.ToggleRowCommand.Execute(row);
                }

                break;
            case -2:
                break;
            case var column:
                // A period's cell shows that period's entries; the Total, everything the table spans.
                viewModel.RequestDrillDown(row, column);
                break;
        }
    }

    /// <summary>
    /// Shift with the wheel scrolls the periods sideways, and so does a touchpad's sideways swipe;
    /// the wheel alone is the page's.
    /// </summary>
    private void OnWheel(PointerWheelEventArgs e)
    {
        if (!_scrolls)
        {
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            HorizontalOffset -= (e.Delta.Y + e.Delta.X) * 60;
            e.Handled = true;
        }
        else if (Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y))
        {
            HorizontalOffset -= e.Delta.X * 60;
            e.Handled = true;
        }
    }

    /// <summary>One of the three layers. It draws its part of the table and passes the pointer on.</summary>
    private sealed class Layer : Control
    {
        private readonly PivotTable _table;
        private readonly Part _part;

        public Layer(PivotTable table, Part part)
        {
            _table = table;
            _part = part;
            ClipToBounds = true;

            if (part == Part.Body)
            {
                PointerMoved += (_, e) => _table.OnBodyMoved(e.GetPosition(this));
                PointerExited += (_, _) => _table.OnBodyExited();
                PointerPressed += (_, e) => _table.OnBodyPressed(e);
                DoubleTapped += (_, e) => _table.OnBodyDoubleTapped(e);
                Cursor = new Cursor(StandardCursorType.Hand);
            }
            else if (part == Part.Footer)
            {
                PointerMoved += (_, e) => _table.OnFooterMoved(e.GetPosition(this));
                PointerExited += (_, _) => ToolTip.SetTip(this, null);
            }

            PointerWheelChanged += (_, e) => _table.OnWheel(e);
        }

        public override void Render(DrawingContext context)
        {
            switch (_part)
            {
                case Part.Header:
                    _table.RenderHeader(context, Bounds.Size);
                    break;
                case Part.Body:
                    _table.RenderBody(context, Bounds.Size);
                    break;
                default:
                    _table.RenderFooter(context, Bounds.Size);
                    break;
            }
        }
    }
}
