using CommunityToolkit.Mvvm.Input;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

public enum CurrencyChangeChoice
{
    /// <summary>Every amount is converted at its own day's rate.</summary>
    Convert,

    /// <summary>The numbers stay and only what is written beside them changes: the wrong currency was chosen before.</summary>
    Relabel,
}

/// <summary>
/// Asked when another main currency is saved while there are amounts: are they to be converted, or
/// were they in the new currency all along? Cancel leaves everything as it is.
/// </summary>
public partial class CurrencyChangeViewModel(string from, string to) : IClosableDialog
{
    public event EventHandler<bool>? RequestClose;

    public CurrencyChangeChoice? Choice { get; private set; }

    public string Title => Loc.F("Change your main currency to {0}?", to);

    public string ConvertExplanation => Loc.F("Convert: every amount is converted from {0} to {1} at the rate of its own day, and what it was stays below it in grey. Saldo makes a backup first. You can change back later and get the same amounts.", from, to);

    public string RelabelExplanation => Loc.F("Only change the symbol: the numbers stay as they are. Choose this when your amounts were in {0} all along.", to);

    public string SyncNote => Loc.T("If you use Saldo on another device too, sync it first, so everything on it is converted as well.");

    [RelayCommand]
    private void Convert() => Close(CurrencyChangeChoice.Convert);

    [RelayCommand]
    private void Relabel() => Close(CurrencyChangeChoice.Relabel);

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(this, false);

    private void Close(CurrencyChangeChoice choice)
    {
        Choice = choice;
        RequestClose?.Invoke(this, true);
    }
}
