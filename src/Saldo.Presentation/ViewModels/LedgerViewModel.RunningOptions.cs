using CommunityToolkit.Mvvm.ComponentModel;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// The running total's options (0.6.1): where the line starts, balance checks and the scale, in
/// one small card opened from the chart's header, so the chart itself carries one line of text
/// and no buttons around it.
/// </summary>
public partial class LedgerViewModel
{
    /// <summary>
    /// The one line under the running total's title: the latest balance check when there is
    /// one, else the starting balance, else nothing. The rest is in the options.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRunningNote))]
    private string _runningNote = string.Empty;

    /// <summary>"Add starting balance…" or "Change starting balance…", in the options.</summary>
    [ObservableProperty]
    private string _startingBalanceMenuText = string.Empty;

    public bool HasRunningNote => RunningNote.Length > 0;

    /// <summary>The "From zero" choice in the options: choosing it switches the scale.</summary>
    public bool ScaleFromZeroChosen
    {
        get => !IsScaleFitted;
        set
        {
            if (value && IsScaleFitted)
            {
                _ = UseScaleAsync(fitted: false);
            }
        }
    }

    /// <summary>The "Fitted" choice in the options.</summary>
    public bool ScaleFittedChosen
    {
        get => IsScaleFitted;
        set
        {
            if (value && !IsScaleFitted)
            {
                _ = UseScaleAsync(fitted: true);
            }
        }
    }

    partial void OnIsScaleFittedChanged(bool value)
    {
        OnPropertyChanged(nameof(ScaleFromZeroChosen));
        OnPropertyChanged(nameof(ScaleFittedChosen));
    }

    private void ShowRunningNote() =>
        RunningNote = HasBalanceChecks ? BalanceCheckText : HasStartingBalance ? StartingBalanceText : string.Empty;
}
