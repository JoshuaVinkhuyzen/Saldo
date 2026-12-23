using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Saldo.Core.Cloud.Sync;
using Saldo.Core.Formatting;
using Saldo.Presentation.Localization;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// The question a device with data asks the first time it meets a cloud with data (0.6.0,
/// feedback-2026-11-27). In 0.5.0 it waited quietly in Settings, where it was easily missed; now
/// it comes up over the page, says what each side holds and which changed last, and nothing is
/// synced until it is answered. Merge both, Use the cloud's data (this device's replaced, after a
/// backup), or Decide later, which leaves both sides as they are.
/// </summary>
public partial class SyncJoinViewModel : IClosableDialog
{
    public SyncJoinViewModel(JoinSummary? summary, IValueFormatter formatter)
    {
        if (summary is null)
        {
            return;
        }

        string When(DateTime utc)
        {
            var local = utc.ToLocalTime();
            return $"{formatter.FormatMediumDate(DateOnly.FromDateTime(local))}, {local.ToString("HH:mm", CultureInfo.InvariantCulture)}";
        }

        HereText = summary.LocalChangedUtc is { } changed
            ? Loc.Plural(summary.LocalEntries, "{0} entry, last changed {1}.", "{0} entries, last changed {1}.", When(changed))
            : Loc.Plural(summary.LocalEntries, "{0} entry.", "{0} entries.");
        var from = summary.CloudDevices.Count == 0 ? string.Empty : " " + Loc.F("(from {0})", string.Join(", ", summary.CloudDevices));
        CloudText = (summary.CloudWrittenUtc is { } written
            ? Loc.Plural(summary.CloudEntries, "{0} entry, last synced {1}.", "{0} entries, last synced {1}.", When(written))
            : Loc.Plural(summary.CloudEntries, "{0} entry.", "{0} entries.")) + from;

        NewerText = (summary.LocalChangedUtc, summary.CloudWrittenUtc) switch
        {
            ({ } here, { } cloud) when cloud > here => Loc.T("The cloud's data changed more recently than this device's."),
            ({ } here, { } cloud) when here > cloud => Loc.T("This device's data changed more recently than the cloud's."),
            _ => null,
        };
    }

    public event EventHandler<bool>? RequestClose;

    /// <summary>The answer; null for Decide later (or Esc).</summary>
    public JoinChoice? Choice { get; private set; }

    public string Title => Loc.T("This device already holds data");

    public string Message => Loc.T("Your cloud holds Saldo data too. Choose what happens to the data on this device. Nothing is synced until you do.");

    /// <summary>"120 entries, last changed 5 Dec 2026, 14:02." Null when the summary is unknown.</summary>
    public string? HereText { get; }

    /// <summary>"340 entries, last synced 6 Dec 2026, 09:10. (from DESKTOP-1)"</summary>
    public string? CloudText { get; }

    public bool HasSummary => HereText is not null;

    /// <summary>Which side changed last, when both say; the hint Joshua asked for ("a more current Google Drive file").</summary>
    public string? NewerText { get; }

    public bool HasNewer => NewerText is not null;

    public string MergeExplanation => Loc.T("Merge both: everything on this device and everything in the cloud, together. Where the same thing was changed on both, the later change is kept and the other is kept aside, so you can put it back.");

    public string ReplaceExplanation => Loc.T("Use the cloud's data: this device's data is replaced by what is in the cloud. What is on this device now is kept as a backup here, and never goes to the cloud.");

    [RelayCommand]
    private void Merge() => Close(JoinChoice.Merge);

    [RelayCommand]
    private void Replace() => Close(JoinChoice.Replace);

    [RelayCommand]
    private void Later() => RequestClose?.Invoke(this, false);

    private void Close(JoinChoice choice)
    {
        Choice = choice;
        RequestClose?.Invoke(this, true);
    }
}
