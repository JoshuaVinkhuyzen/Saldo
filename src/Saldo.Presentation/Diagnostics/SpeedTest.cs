using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Saldo.Core.Analytics;
using Saldo.Core.Diagnostics;
using Saldo.Core.Services;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Diagnostics;

/// <summary>
/// What a head does for <see cref="SpeedTest"/>: wait until the window has caught up, and scroll.
/// Each UI framework does these its own way; the steps of the test are the same for all.
/// </summary>
public interface ISpeedTestHost
{
    /// <summary>"Avalonia", with any variant: written beside the results.</summary>
    string Name { get; }

    /// <summary>
    /// Waits until the window has done everything the last change asked of it: the UI thread idle,
    /// one frame drawn, and the UI thread idle again. So every figure includes up to one frame
    /// (about 17 ms at 60 Hz) of waiting, alike for every head.
    /// </summary>
    Task SettledAsync();

    /// <summary>Scrolls the Ledger's table down by one screenful. False when it is already at the end, or not there.</summary>
    bool ScrollLedger();

    /// <summary>Scrolls the Analytics page down by one screenful. False when it is already at the end, or not there.</summary>
    bool ScrollAnalytics();

    /// <summary>Closes the app once the results are written.</summary>
    void Close();
}

/// <summary>
/// Times the heaviest screens, the same way in every head: WPF and Avalonia were compared with it
/// in 0.3.0 (docs/plans.md, "One UI"). Runs only when <see cref="Variable"/> names a file for the results:
/// the app then works through the steps by itself, with no automation client attached and no
/// mouse or keyboard involved, writes what it measured, and closes.
/// <para>
/// Each step is timed twice: <b>total</b>, from the change to the window having caught up (it
/// includes the database and, for Analytics, the 160 ms the page waits for a choice to settle);
/// and <b>UI</b>, from the moment the page's data started to change to the window having caught up
/// — the part that differs between UI frameworks.
/// </para>
/// </summary>
public sealed class SpeedTest
{
    /// <summary>Names the file the results go to. Unset, nothing is timed.</summary>
    public const string Variable = "SALDO_SPEEDTEST";

    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(60);

    private readonly List<(string Step, double Total, double? Ui)> _results = [];
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly MainViewModel _main;
    private readonly ISpeedTestHost _host;
    private readonly ILog _log;
    private readonly IDateTimeProvider _clock;
    private readonly string _outputPath;

    // When a page's data first changed after the step began: where its UI time starts.
    private TimeSpan? _dataChanged;

    /// <summary>
    /// Made before the window shows, so its own handlers on the lists the pages refill run before
    /// the views' — the UI time then starts before the view has done anything.
    /// </summary>
    public SpeedTest(MainViewModel main, ISpeedTestHost host, ILog log, IDateTimeProvider clock, string outputPath)
    {
        _main = main;
        _host = host;
        _log = log;
        _clock = clock;
        _outputPath = outputPath;

        main.LedgerViewModel.Entries.CollectionChanged += (_, _) => _dataChanged ??= _watch.Elapsed;
        main.AnalyticsViewModel.ColumnHeaders.CollectionChanged += (_, _) => _dataChanged ??= _watch.Elapsed;
    }

    /// <summary>Where the results should go, or null when no speed test was asked for.</summary>
    public static string? RequestedOutput =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } path ? Path.GetFullPath(path) : null;

    public async Task RunAsync()
    {
        try
        {
            await StepsAsync();
        }
        catch (Exception ex)
        {
            _log.Error("The speed test failed.", ex);
            _results.Add(("FAILED: " + ex.GetType().Name + ": " + ex.Message, 0, null));
        }

        Write();
        _host.Close();
    }

    private async Task StepsAsync()
    {
        var ledger = _main.LedgerViewModel;
        var analytics = _main.AnalyticsViewModel;

        // Start: from the process starting to the first page drawn with its data.
        await WaitUntilAsync(ledger, () => !ledger.IsLoading && ledger.HasEntries);
        await _host.SettledAsync();
        using (var process = Process.GetCurrentProcess())
        {
            _results.Add(("Start: process start to the Ledger drawn", (DateTime.Now - process.StartTime).TotalMilliseconds, null));
        }

        // ---- the Ledger with every entry ----
        for (var i = 1; i <= 3; i++)
        {
            await TimeLedgerAsync($"Ledger: Lifetime, every entry #{i}", ledger, () => ledger.SelectPresetCommand.Execute(DateRangePreset.Lifetime));
            if (i == 1)
            {
                _results.Add(("  (entries shown)", ledger.Entries.Count, null));
                await TimeScrollingAsync("Ledger: scroll the table one screen", _host.ScrollLedger, 40);
            }

            await TimeLedgerAsync($"Ledger: back to Past month #{i}", ledger, () => ledger.SelectPresetCommand.Execute(DateRangePreset.Month));
        }

        // ---- the Analytics pivot ----
        await TimeAnalyticsAsync("Analytics: first visit", analytics, () => _main.NavigateTo("Analytics"));

        // A whole year, so every week has entries.
        var year = _clock.Today.Year - 1;
        if (analytics.SelectedYear != year)
        {
            await TimeAnalyticsAsync($"Analytics: year {year}, months", analytics, () => analytics.SelectedYear = year);
        }

        await TimeAnalyticsAsync("Analytics: Group by weeks", analytics, () => analytics.Columns = TimeGranularity.Week);
        await TimeAsync("Analytics: expand every category (weeks)", () =>
        {
            foreach (var row in analytics.Rows.Where(r => r.HasChildren && !r.IsExpanded).ToList())
            {
                analytics.ToggleRowCommand.Execute(row);
            }

            return Task.CompletedTask;
        });
        _results.Add(("  (rows shown)", analytics.FlatRows.Count, null));
        _results.Add(("  (columns)", analytics.ColumnHeaders.Count, null));

        for (var i = 1; i <= 3; i++)
        {
            await TimeAnalyticsAsync($"Analytics: change year, weeks, expanded #{i}", analytics, () => analytics.SelectedYear = year - 1);
            await TimeAnalyticsAsync($"Analytics: change year back, weeks, expanded #{i}", analytics, () => analytics.SelectedYear = year);
        }

        for (var i = 1; i <= 3; i++)
        {
            await TimeAnalyticsAsync($"Analytics: Group by months, expanded #{i}", analytics, () => analytics.Columns = TimeGranularity.Month);
            await TimeAnalyticsAsync($"Analytics: Group by weeks, expanded #{i}", analytics, () => analytics.Columns = TimeGranularity.Week);
        }

        await TimeScrollingAsync("Analytics: scroll the page one screen", _host.ScrollAnalytics, 20);

        // ---- search (0.5.0): typed a letter at a time, as fast as a quick typist ----
        await TimeTypingAsync("Analytics: search 'groceries' (weeks, expanded)", analytics, "groceries");
        await TimeAnalyticsAsync("Analytics: clear the search (weeks, expanded)", analytics, () => analytics.ClearSearchCommand.Execute(null));
        await TimeAnalyticsAsync("Analytics: All years", analytics, () => analytics.SelectedYear = null);
        await TimeTypingAsync("Analytics: search 'monthly' (all years)", analytics, "monthly");
        await TimeTypingAsync("Analytics: search 'monthly index' (all years)", analytics, "monthly index");
        await TimeAnalyticsAsync("Analytics: clear the search (all years)", analytics, () => analytics.ClearSearchCommand.Execute(null));

        // ---- the sliders (0.4.0): every step drawn, from the value changing to the next frame ----
        var fund = _main.EmergencyFundViewModel;
        _main.NavigateTo("EmergencyFund");
        await WaitUntilAsync(fund, () => fund.TargetText.Length > 0);
        await _host.SettledAsync();
        var months = Enumerable.Range(fund.Months + 1, EmergencyFundViewModel.MaximumMonths - fund.Months)
            .Concat(Enumerable.Range(EmergencyFundViewModel.MinimumMonths, EmergencyFundViewModel.MaximumMonths - 1).Reverse())
            .ToList();
        await TimeSliderAsync("Emergency fund: months slider, one step", months, value => fund.Months = value, () => fund.TargetText);

        var investments = _main.InvestmentViewModel;
        _main.NavigateTo("Investments");
        await WaitUntilAsync(investments, () => investments.Chart.Scenarios.Count > 0);
        await _host.SettledAsync();
        var years = Enumerable.Range(investments.ProjectionYears + 1, investments.MaximumProjectionYears - investments.ProjectionYears)
            .Concat(Enumerable.Range(investments.MinimumProjectionYears, investments.MaximumProjectionYears - 1).Reverse())
            .ToList();
        await TimeSliderAsync("Investments: years slider, one step", years, value => investments.ProjectionYears = value, () => investments.ExpectedEnd);
    }

    /// <summary>
    /// A drag without a pause: each value set as the slider would set it, then the window waited
    /// for. Counts the steps whose figure did not change, which would mean it was held back.
    /// </summary>
    private async Task TimeSliderAsync(string step, IReadOnlyList<int> values, Action<int> set, Func<string> figure)
    {
        var times = new List<double>();
        var held = 0;
        var drag = Stopwatch.StartNew();
        foreach (var value in values)
        {
            var before = figure();
            var watch = Stopwatch.StartNew();
            set(value);
            await _host.SettledAsync();
            times.Add(watch.Elapsed.TotalMilliseconds);
            if (figure() == before)
            {
                held++;
            }
        }

        drag.Stop();
        times.Sort();
        _results.Add((step + $", median of {times.Count}", times[times.Count / 2], null));
        _results.Add((step + ", slowest", times[^1], null));
        _results.Add((step + ": the whole drag", drag.Elapsed.TotalMilliseconds, null));
        _results.Add((step + ": steps whose figure did not change", held, null));
    }

    /// <summary>
    /// Typing into Analytics' search box: each letter 90 ms after the last (no pause long enough
    /// for the debounce), each timed until the window caught up, which shows whether typing
    /// stutters; then the last letter until the page has loaded what was typed.
    /// </summary>
    private async Task TimeTypingAsync(string step, AnalyticsViewModel analytics, string text)
    {
        var start = analytics.SearchText;
        var letters = new List<double>();
        for (var length = start.Length + 1; length < text.Length; length++)
        {
            var watch = Stopwatch.StartNew();
            analytics.SearchText = text[..length];
            await _host.SettledAsync();
            letters.Add(watch.Elapsed.TotalMilliseconds);
            await Task.Delay(Math.Max(0, 90 - (int)watch.ElapsedMilliseconds));
        }

        if (letters.Count > 0)
        {
            letters.Sort();
            _results.Add((step + $": a letter, median of {letters.Count}", letters[letters.Count / 2], null));
            _results.Add((step + ": a letter, slowest", letters[^1], null));
        }

        await TimeAnalyticsAsync(step + ": last letter to the page loaded", analytics, () => analytics.SearchText = text);
        _results.Add(("  (entries matched)", analytics.MatchCount, null));
    }

    // ---- timing ------------------------------------------------------------------------------------

    /// <summary>A step with nothing to wait for but the window: total only.</summary>
    private async Task TimeAsync(string step, Func<Task> change)
    {
        await _host.SettledAsync();
        var watch = Stopwatch.StartNew();
        await change();
        await _host.SettledAsync();
        _results.Add((step, watch.Elapsed.TotalMilliseconds, watch.Elapsed.TotalMilliseconds));
    }

    private Task TimeLedgerAsync(string step, LedgerViewModel ledger, Action change) =>
        TimeLoadAsync(step, ledger, () => ledger.IsLoading, change);

    private Task TimeAnalyticsAsync(string step, AnalyticsViewModel analytics, Action change) =>
        TimeLoadAsync(step, analytics, () => analytics.IsLoading, change);

    /// <summary>
    /// A step that makes a page load: it ends once the load has finished and the window caught up.
    /// The UI part starts when the first list the page refills after its query first changes
    /// (the Ledger's entries, the pivot's column headers).
    /// </summary>
    private async Task TimeLoadAsync(string step, INotifyPropertyChanged page, Func<bool> isLoading, Action change)
    {
        await _host.SettledAsync();

        var started = _watch.Elapsed;
        _dataChanged = null;
        var sawLoading = false;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != "IsLoading")
            {
                return;
            }

            if (isLoading())
            {
                sawLoading = true;
            }
            else if (sawLoading)
            {
                done.TrySetResult();
            }
        }

        page.PropertyChanged += OnPropertyChanged;
        try
        {
            change();
            if (await Task.WhenAny(done.Task, Task.Delay(StepTimeout)) != done.Task)
            {
                throw new TimeoutException($"{step} did not finish loading.");
            }

            await _host.SettledAsync();
        }
        finally
        {
            page.PropertyChanged -= OnPropertyChanged;
        }

        var end = _watch.Elapsed;
        _results.Add((step, (end - started).TotalMilliseconds, _dataChanged is { } changed && changed >= started ? (end - changed).TotalMilliseconds : null));
    }

    private async Task TimeScrollingAsync(string step, Func<bool> scroll, int steps)
    {
        var times = new List<double>();
        await _host.SettledAsync();
        for (var i = 0; i < steps; i++)
        {
            var watch = Stopwatch.StartNew();
            if (!scroll())
            {
                break;
            }

            await _host.SettledAsync();
            times.Add(watch.Elapsed.TotalMilliseconds);
        }

        if (times.Count == 0)
        {
            _results.Add((step + ": nothing to scroll", 0, null));
            return;
        }

        times.Sort();
        _results.Add((step + $", median of {times.Count}", times[times.Count / 2], null));
        _results.Add((step + ", slowest", times[^1], null));
    }

    private static async Task WaitUntilAsync(INotifyPropertyChanged source, Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + StepTimeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The first page did not load.");
            }

            await Task.Delay(20);
        }
    }

    private void Write()
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"# Saldo speed test, {_host.Name}, {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        text.AppendLine("# step\ttotal ms\tUI ms");
        foreach (var (step, total, ui) in _results)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{step}\t{total:0}\t{(ui is { } u ? u.ToString("0", CultureInfo.InvariantCulture) : "")}");
            _log.Info($"Speed test ({_host.Name}): {step}: {total:0} ms{(ui is { } v ? $", UI {v:0} ms" : "")}");
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_outputPath)!);
            File.WriteAllText(_outputPath, text.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error("The speed test's results could not be written.", ex);
        }
    }
}
