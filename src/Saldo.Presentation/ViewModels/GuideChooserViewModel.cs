using CommunityToolkit.Mvvm.Input;

namespace Saldo.Presentation.ViewModels;

/// <summary>One thing Getting started can explain: a page's guide, or the first-time setup.</summary>
public sealed record GuideChoice(string Key, string Title, string Description)
{
    // What a screen reader says for the item; a record's own text would be its field list.
    public override string ToString() => Localization.Loc.T(Title);
}

/// <summary>
/// Settings → Getting started: "what do you need help with?". Picking a page takes you there and
/// runs its guide; picking the setup runs the first-time setup again.
/// </summary>
public partial class GuideChooserViewModel : IClosableDialog
{
    /// <summary>The key of <see cref="Choices"/> that means "the first-time setup", not a page.</summary>
    public const string SetupKey = "Setup";

    public event EventHandler<bool>? RequestClose;

    public static IReadOnlyList<GuideChoice> Choices { get; } =
    [
        new("Ledger", "Ledger", "Adding entries, periods, the running total and the filter."),
        new("Analytics", "Analytics", "The table of categories against time and the charts below it."),
        new("Investments", "Investments", "Holdings, valuations and the three possible futures."),
        new("Debt", "Debt", "Debts, balance updates and when each is paid off."),
        new("EmergencyFund", "Emergency fund", "What a safety buffer should hold, and where that comes from."),
        new("Settings", "Settings", "Look, language, currency, categories and backups."),
        new(SetupKey, "The first-time setup", "Language, look, currency, what you have saved and Google Drive, step by step."),
    ];

    /// <summary>What was picked, once the dialog closes with true.</summary>
    public GuideChoice? Chosen { get; private set; }

    [RelayCommand]
    private void Choose(GuideChoice choice)
    {
        Chosen = choice;
        RequestClose?.Invoke(this, true);
    }

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(this, false);
}
