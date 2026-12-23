using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Saldo.Presentation.Diagnostics;
using Saldo.UI.Views;

namespace Saldo.UI.Services;

/// <summary>The Avalonia side of <see cref="SpeedTest"/>: how this UI waits, and scrolls.</summary>
public sealed class SpeedTestHost(ShellView shell, Action<int> shutdown) : ISpeedTestHost
{
    public string Name => "Avalonia" + (Environment.GetEnvironmentVariable(AnalyticsView.PivotVariable) is { Length: > 0 } pivot ? $" (pivot: {pivot})" : string.Empty);

    public async Task SettledAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

        if (TopLevel.GetTopLevel(shell) is { } top)
        {
            var frame = new TaskCompletionSource();
            top.RequestAnimationFrame(_ => frame.TrySetResult());
            await frame.Task;
        }

        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    public bool ScrollLedger() =>
        ScrollDown(shell.Page.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault(g => g.Name == "EntriesGrid"));

    public bool ScrollAnalytics() =>
        ScrollDown(shell.Page.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.Name == "PageScroller"));

    public void Close() => shutdown(0);

    private int _ledgerRow;

    /// <summary>Brings the row one screenful further down into view, as scrolling a page down does.</summary>
    private bool ScrollDown(DataGrid? grid)
    {
        if (grid?.ItemsSource is not System.Collections.IList { Count: > 0 } rows || grid.RowHeight <= 0)
        {
            return false;
        }

        var perScreen = Math.Max(1, (int)(grid.Bounds.Height / grid.RowHeight) - 1);
        if (_ledgerRow == 0)
        {
            _ledgerRow = perScreen;
        }

        if (_ledgerRow >= rows.Count - 1)
        {
            return false;
        }

        _ledgerRow = Math.Min(rows.Count - 1, _ledgerRow + perScreen);
        grid.ScrollIntoView(rows[_ledgerRow], null);
        return true;
    }

    private static bool ScrollDown(ScrollViewer? scroller)
    {
        if (scroller is null || scroller.Offset.Y >= scroller.ScrollBarMaximum.Y - 0.5)
        {
            return false;
        }

        scroller.Offset = new Vector(scroller.Offset.X, Math.Min(scroller.ScrollBarMaximum.Y, scroller.Offset.Y + scroller.Viewport.Height));
        return true;
    }
}
