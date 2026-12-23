using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;
using Saldo.Core.Dtos;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

namespace Saldo.Presentation.ViewModels;

/// <summary>A choice of look, with the colours it shows in its little preview.</summary>
public sealed record ThemeChoice(AppTheme Theme, string Name, string Description, string Ground, string Surface, string Ink, string Accent)
{
    // What a screen reader announces for the card.
    public override string ToString() => Loc.T(Name);
}

/// <summary>
/// The first-run setup, shown once (Settings → Getting started can show the page guides again):
/// language, look, currency, what is saved now (the starting balance, optional), Google Drive,
/// and whether pages explain themselves on first visit. Language and look apply as they are
/// picked, so the window itself changes; everything is saved when the setup is finished or skipped.
/// </summary>
public partial class WelcomeViewModel : ObservableObject, IClosableDialog
{
    public const int StepCount = 6;

    /// <summary>The optional step that asks what is saved now: the ledger's starting balance.</summary>
    public const int SavedStep = 3;

    /// <summary>
    /// What a new ledger starts with, so the first entry has somewhere to go: a handful of
    /// categories most households have, created in the language chosen. English here; each name
    /// is a translation key.
    /// </summary>
    private static readonly (string Name, string[] Subcategories)[] Starters =
    [
        ("Groceries", []),
        ("Home", ["Rent or mortgage", "Energy and water", "Internet and phone"]),
        ("Transport", ["Fuel", "Public transport"]),
        ("Health", []),
        ("Insurance", []),
        ("Going out", []),
        ("Clothing", []),
        ("Subscriptions", []),
        ("Gifts", []),
        ("Salary", []),
        ("Other", []),
    ];

    private readonly ISettingsService _settings;
    private readonly IFormatSettingsService _formats;
    private readonly IValueFormatter _formatter;
    private readonly ICategoryService _categories;
    private readonly IStartingBalanceService _startingBalances;
    private readonly IThemeService _themes;
    private readonly IDateTimeProvider _clock;
    private readonly Guides _guides;
    private readonly StartupState _startup;

    public event EventHandler<bool>? RequestClose;

    public static IReadOnlyList<ThemeChoice> Themes { get; } =
    [
        new(AppTheme.Light, "Light", "Warm cream and white cards.", "#FBF8F3", "#FFFFFF", "#2A2622", "#1F6A5C"),
        new(AppTheme.Dark, "Dark", "True black: on an OLED screen those pixels switch off.", "#000000", "#0B0B0B", "#ECE8E3", "#4DB39C"),
        new(AppTheme.Midnight, "Midnight", "A deep blue-black that keeps the screen lit.", "#0B1120", "#131C30", "#E6EAF2", "#4DB39C"),
    ];

    /// <summary>
    /// The languages that can be chosen first, then the ones still to come. One list for good: the
    /// English name under each follows a change of language by itself (<c>{l:Tr}</c>). It used to
    /// be replaced on every change, which cleared and re-made the list's selection while it was
    /// being picked from (bug W-L9, 0.4.0).
    /// </summary>
    public IReadOnlyList<Language> Languages { get; } = Loc.Languages;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirstStep), nameof(IsLastStep), nameof(StepText))]
    private int _step;

    [ObservableProperty]
    private Language _selectedLanguage = Loc.Current;

    [ObservableProperty]
    private ThemeChoice _selectedTheme;

    [ObservableProperty]
    private string _currencySymbol;

    [ObservableProperty]
    private string _currencyCode;

    [ObservableProperty]
    private string _moneyPreview = string.Empty;

    [ObservableProperty]
    private string _datePreview = string.Empty;

    /// <summary>True: "yes, when it is ready". Asked now so Saldo can offer it later without nagging.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeclinesGoogleDrive))]
    private bool _wantsGoogleDrive;

    /// <summary>The "No thanks" pill: the other side of <see cref="WantsGoogleDrive"/>.</summary>
    public bool DeclinesGoogleDrive
    {
        get => !WantsGoogleDrive;
        set => WantsGoogleDrive = !value;
    }

    [ObservableProperty]
    private bool _showGuides = true;

    /// <summary>Whether to begin with the starter categories. Only asked of a ledger that has none of its own.</summary>
    [ObservableProperty]
    private bool _addStarterCategories = true;

    [ObservableProperty]
    private bool _canAddStarterCategories;

    /// <summary>The starter set, named in the language chosen: "Groceries, Home, Transport, …".</summary>
    public string StarterNames => string.Join(", ", Starters.Select(s => Loc.T(s.Name)));

    // ---- what is saved now: the starting balance, optional ----------------------------------------

    /// <summary>What the user has saved, as typed; empty skips it.</summary>
    [ObservableProperty]
    private string _savedText = string.Empty;

    /// <summary>What was understood, in the currency chosen: "= € 4.000,00".</summary>
    [ObservableProperty]
    private string? _savedPreview;

    [ObservableProperty]
    private bool _savedInvalid;

    /// <summary>The day it is for: today on a new ledger, the day before the first entry otherwise.</summary>
    [ObservableProperty]
    private DateOnly? _savedDate;

    [ObservableProperty]
    private bool _savedDateInvalid;

    [ObservableProperty]
    private string? _savedError;

    public string SavedHint => _formatter.FormatAmountForEditing(0m);

    public bool IsFirstStep => Step == 0;

    public bool IsLastStep => Step == StepCount - 1;

    public string StepText => Loc.F("Step {0} of {1}", Step + 1, StepCount);

    public WelcomeViewModel(
        ISettingsService settings,
        IFormatSettingsService formats,
        IValueFormatter formatter,
        ICategoryService categories,
        IStartingBalanceService startingBalances,
        IThemeService themes,
        IDateTimeProvider clock,
        Guides guides,
        StartupState startup)
    {
        _settings = settings;
        _formats = formats;
        _formatter = formatter;
        _categories = categories;
        _startingBalances = startingBalances;
        _themes = themes;
        _clock = clock;
        _guides = guides;
        _startup = startup;
        _selectedTheme = Themes.First(t => t.Theme == themes.Current);
        _currencySymbol = formatter.Settings.CurrencySymbol;
        _currencyCode = formatter.Settings.CurrencyCode;
        UpdatePreview();
        Loc.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(StepText));
            OnPropertyChanged(nameof(StarterNames));
            SelectedLanguage = Loc.Current;
        };

        _savedDate = clock.Today;
        _ = LookAtSetupAsync();
        _ = LookAtCategoriesAsync();
        _ = LookAtStartingBalanceAsync();
    }

    /// <summary>Run again from Settings, the step shows the starting balance there is, or the date one would start on.</summary>
    private async Task LookAtStartingBalanceAsync()
    {
        try
        {
            var existing = await _startingBalances.GetAsync();
            if (existing is not null)
            {
                SavedDate = existing.Date;
                SavedText = _formatter.FormatAmountForEditing(existing.Amount);
            }
            else
            {
                SavedDate = await _startingBalances.SuggestDateAsync();
            }
        }
        catch (Exception ex)
        {
            Errors.Note("The setup could not look at the starting balance.", ex);
        }
    }

    /// <summary>The starter set is for an empty ledger; one that already has categories of its own is left alone.</summary>
    private async Task LookAtCategoriesAsync()
    {
        try
        {
            var existing = await _categories.GetCategoryTreeAsync(includeArchived: true);
            CanAddStarterCategories = existing.All(c => c.Category.PortfolioCategory != Core.Enums.PortfolioCategory.None);
        }
        catch (Exception ex)
        {
            Errors.Note("The setup could not look at the categories.", ex);
        }
    }

    partial void OnSelectedLanguageChanged(Language value)
    {
        // The list hands back a null while it is being replaced.
        if (value is null || value == Loc.Current)
        {
            return;
        }

        // Month names first: views rewrite their dates when Loc announces the change.
        _formatter.SetLanguage(value.Tag);
        Loc.SetLanguage(value.Tag);
    }

    partial void OnSelectedThemeChanged(ThemeChoice value)
    {
        if (value is not null)
        {
            _themes.Apply(value.Theme);
        }
    }

    partial void OnCurrencySymbolChanged(string value) => UpdatePreview();

    partial void OnSavedTextChanged(string value)
    {
        SavedInvalid = false;
        SavedError = null;
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        var preview = new ValueFormatter(_formatter.Settings with { CurrencySymbol = CurrencySymbol });
        MoneyPreview = preview.FormatMoney(1234.56m);
        DatePreview = preview.FormatDate(_clock.Today);
        SavedPreview = TryReadSaved(out var saved) && saved is { } amount ? "= " + preview.FormatMoney(Core.Money.Round(amount)) : null;
    }

    /// <summary>The amount typed on the saved step: true with null when nothing was typed (the step is skipped), false when it can't be read.</summary>
    private bool TryReadSaved(out decimal? amount)
    {
        amount = null;
        if (string.IsNullOrWhiteSpace(SavedText))
        {
            return true;
        }

        if (!_formatter.TryParseAmount(SavedText, out var typed) || typed < 0m || typed > Core.Money.Largest)
        {
            return false;
        }

        amount = typed;
        return true;
    }

    [RelayCommand]
    private void Next()
    {
        // The saved step may be left empty, but not left with something that can't be used.
        if (Step == SavedStep && !CheckSaved())
        {
            return;
        }

        if (Step < StepCount - 1)
        {
            Step++;
        }
    }

    private bool CheckSaved()
    {
        SavedError = null;
        if (!TryReadSaved(out _))
        {
            SavedInvalid = true;
            SavedError = Loc.T("Enter what you had saved on that date: zero or more.");
            return false;
        }

        if (SavedDateInvalid || SavedDate is not { } date || date > _clock.Today)
        {
            SavedError = SavedDate > _clock.Today
                ? Loc.T("A starting balance can't be dated after today.")
                : Loc.F("Enter the date like {0}.", _formatter.FormatDate(_clock.Today));
            return false;
        }

        return true;
    }

    [RelayCommand]
    private void Back()
    {
        if (Step > 0)
        {
            Step--;
        }
    }

    // The setup of a new ledger ends with its last button or Skip setup, which save what was
    // picked. Run again from Settings, it can be left like any dialog.
    private bool _canLeave;

    /// <summary>Whether the setup has been finished before, so leaving it loses nothing.</summary>
    private async Task LookAtSetupAsync()
    {
        try
        {
            _canLeave = await _settings.GetAsync(SettingKeys.SetupCompleted, false);
        }
        catch (Exception ex)
        {
            Errors.Note("The setup could not see whether it was finished before.", ex);
        }
    }

    /// <summary>
    /// Esc and a phone's Back go back a step. On the first step of a new ledger's setup they do
    /// nothing: closing it there saved nothing, and the whole setup came again at the next start.
    /// </summary>
    public bool OnDismiss()
    {
        if (!IsFirstStep)
        {
            Step--;
            return false;
        }

        return _canLeave;
    }

    /// <summary>Done or skipped: what was picked so far is kept, and the setup is not shown again.</summary>
    [RelayCommand]
    private async Task FinishAsync()
    {
        try
        {
            // The choices belong together: one write.
            await _settings.SetManyAsync(new Dictionary<string, string>
            {
                [SettingKeys.Theme] = SelectedTheme.Theme.ToString(),
                [SettingKeys.Language] = Loc.Current.Tag,
                [SettingKeys.GoogleDriveWanted] = SettingsService.ToText(WantsGoogleDrive),
            });
            await _guides.SetEnabledAsync(ShowGuides);

            // A new database took its formats from Windows without storing them; storing them
            // now makes them the user's, rather than something worked out again at each start.
            var formats = _formatter.Settings with { CurrencySymbol = CurrencySymbol, CurrencyCode = CurrencyCode };
            if (FormatSettingsService.Validate(formats) is null && (formats != _formatter.Settings || _startup.IsFirstRun))
            {
                await _formats.SaveAsync(formats);
                _formatter.Update(formats);
                WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Formats));
            }

            await PrepareCategoriesAsync();
            await SaveStartingBalanceAsync();
            await _settings.SetAsync(SettingKeys.SetupCompleted, true);
            _startup.IsFirstRun = false;
        }
        catch (Exception ex)
        {
            // The setup must never trap the user: note it and let them in.
            Errors.Note("The first-time setup could not save everything.", ex);
        }

        RequestClose?.Invoke(this, true);
    }

    /// <summary>
    /// What is saved now becomes the ledger's starting balance, when something usable was typed.
    /// Left empty, nothing changes: the setup never removes one. Something unusable left behind by
    /// "Skip setup" is let go rather than trapping the user.
    /// </summary>
    private async Task SaveStartingBalanceAsync()
    {
        if (!TryReadSaved(out var amount) || amount is not { } saved || SavedDateInvalid || SavedDate is not { } date || date > _clock.Today)
        {
            return;
        }

        try
        {
            await _startingBalances.SetAsync(saved, date);
            WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Entries));
        }
        catch (Core.UserErrorException ex)
        {
            Errors.Note("The starting balance from the setup could not be saved.", ex);
        }
    }

    /// <summary>
    /// On a new ledger the built-in Investment, Pension and Debt do not exist yet: they are created in
    /// the chosen language once the setup closes (<see cref="BuiltInCategories"/>). When the setup
    /// is run again from Settings they do exist; if they still carry a name Saldo gave them, they
    /// take the chosen language's. Then the starter set, if wanted.
    /// </summary>
    private async Task PrepareCategoriesAsync()
    {
        var changed = false;
        var builtIns = (await _categories.GetPortfolioCategoriesAsync())
            .Concat(await _categories.GetPortfolioCategoriesAsync(Core.Enums.PortfolioCategory.Debt));
        foreach (var category in builtIns)
        {
            var english = category.PortfolioCategory switch
            {
                Core.Enums.PortfolioCategory.Investment => "Investment",
                Core.Enums.PortfolioCategory.Pension => "Pension",
                _ => "Debt",
            };
            var wanted = Loc.T(english);
            if (category.Name != wanted && Loc.EveryTranslation(english).Contains(category.Name))
            {
                try
                {
                    await _categories.UpdateCategoryAsync(category.Id, wanted);
                    changed = true;
                }
                catch (Core.UserErrorException)
                {
                    // The name is taken by a category of the user's own: leave the built-in as it is.
                }
            }
        }

        if (CanAddStarterCategories && AddStarterCategories)
        {
            var starters = Starters
                .Select(s => new StarterCategory(Loc.T(s.Name), s.Subcategories.Select(Loc.T).ToList()))
                .ToList();
            changed |= await _categories.CreateStarterCategoriesAsync(starters) > 0;
        }

        if (changed)
        {
            WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Categories));
        }
    }
}
