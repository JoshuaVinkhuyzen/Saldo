using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saldo.Core.Cloud.Sync;
using Saldo.Core.Entities;
using Saldo.Core.Formatting;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

/// <summary>One conflict in the list: what happened, what was kept, and what was set aside.</summary>
public sealed partial class SyncConflictRow(SyncConflictInfo info, string title, string kept, string aside, string when) : ObservableObject
{
    public SyncConflictInfo Info { get; } = info;

    public string Title { get; } = title;

    public string Kept { get; } = kept;

    public string Aside { get; } = aside;

    public string When { get; } = when;

    public bool CanPutBack => Info.CanPutBack;

    public bool WasPutBack => Info.Status == SyncConflictStatus.PutBack;
}

/// <summary>
/// What sync kept aside (0.5.0): each clash it settled, the version kept and the one set aside.
/// "Put back" makes the one set aside current again, everywhere, and keeps the other in its place;
/// "Dismiss" leaves things as they are. Nothing here is ever lost by sync.
/// </summary>
public partial class SyncConflictsViewModel(SyncService sync, IValueFormatter formatter) : ObservableObject, IClosableDialog
{
    public event EventHandler<bool>? RequestClose;

    public ObservableCollection<SyncConflictRow> Conflicts { get; } = [];

    [ObservableProperty]
    private bool _isEmpty;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PutBackCommand), nameof(DismissCommand))]
    private bool _isBusy;

    private bool NotBusy(SyncConflictRow? row) => !IsBusy && row is not null;

    public async Task LoadAsync()
    {
        try
        {
            var conflicts = await sync.ListConflictsAsync();
            Conflicts.Clear();
            foreach (var info in conflicts)
            {
                Conflicts.Add(Describe(info));
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }

        IsEmpty = Conflicts.Count == 0;
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task PutBackAsync(SyncConflictRow? row) => DoAsync(row, id => sync.PutBackAsync(id));

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task DismissAsync(SyncConflictRow? row) => DoAsync(row, id => sync.DismissAsync(id));

    private async Task DoAsync(SyncConflictRow? row, Func<Guid, Task> action)
    {
        if (row is null)
        {
            return;
        }

        ErrorMessage = null;
        IsBusy = true;
        try
        {
            await action(row.Info.Id);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Close() => RequestClose?.Invoke(this, true);

    // ---- words ------------------------------------------------------------------------------------

    private SyncConflictRow Describe(SyncConflictInfo info)
    {
        var title = info.Kind switch
        {
            SyncConflictKind.SameDay when info.Table == SyncTables.BalanceChecks => Loc.T("Two balance checks on the same day"),
            SyncConflictKind.SameDay => Loc.T("Two valuations of one holding on the same day"),
            SyncConflictKind.StartingBalance => Loc.T("Two starting balances"),
            SyncConflictKind.Merged => Loc.T("Two categories of the same name, merged into one"),
            SyncConflictKind.KeptInUse => Loc.T("Deleted on one device, but in use on another: kept"),
            _ => info.Table switch
            {
                SyncTables.Entries => Loc.T("An entry changed on two devices"),
                SyncTables.Valuations => Loc.T("A valuation changed on two devices"),
                SyncTables.Settings => Loc.T("A setting changed on two devices"),
                SyncTables.StartingBalances => Loc.T("The starting balance changed on two devices"),
                SyncTables.BalanceChecks => Loc.T("A balance check changed on two devices"),
                _ => Loc.T("A category changed on two devices"),
            },
        };

        var local = info.DetectedUtc.ToLocalTime();
        var when = $"{formatter.FormatMediumDate(DateOnly.FromDateTime(local))}, {local.ToString("HH:mm", CultureInfo.InvariantCulture)}";
        var putBack = info.Status == SyncConflictStatus.PutBack;
        return new SyncConflictRow(
            info,
            title,
            (putBack ? Loc.T("Now: ") : Loc.T("Kept: ")) + Describe(info.Won, info.Names),
            (putBack ? Loc.T("Before it was put back: ") : Loc.T("Set aside: ")) + Describe(info.Lost, info.Names),
            when);
    }

    private string Describe(SyncVersion? version, IReadOnlyDictionary<string, string> names)
    {
        if (version is null || version.Deleted)
        {
            return Loc.T("deleted");
        }

        string Name(string column) => version[column] is { } uid ? names.GetValueOrDefault(uid, "?") : string.Empty;
        string Path() => version["Subcategory"] is null ? Name("Category") : $"{Name("Category")} › {Name("Subcategory")}";
        string Money(string column) => decimal.TryParse(version[column], NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) ? formatter.FormatMoney(amount) : string.Empty;
        string Day() => DateOnly.TryParseExact(version["Date"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? formatter.FormatDate(date) : string.Empty;

        return version.Key.Table switch
        {
            SyncTables.Entries => string.Join(" · ", new[]
            {
                Day(),
                (version["Type"] == "Income" ? "+" : "-") + Money("Amount"),
                Path(),
                version["Description"],
                version["Deleted"] == "true" ? Loc.T("deleted") : null,
            }.Where(p => !string.IsNullOrEmpty(p))),
            SyncTables.Valuations => $"{Path()}: {Money("Value")}, {Day()}",
            SyncTables.StartingBalances or SyncTables.BalanceChecks => $"{Money("Amount")}, {Day()}",
            SyncTables.Categories => $"{version["Name"]} ({version["Color"]})" + (version["Archived"] == "true" ? ", " + Loc.T("archived") : string.Empty),
            SyncTables.Subcategories => $"{Name("Category")} › {version["Name"]}",
            _ => version.Key.Key == SyncTables.FormatsKey ? Loc.T("Amounts and dates") : $"{version.Key.Key}: {version["Value"]}",
        };
    }
}
