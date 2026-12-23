using Saldo.Core.Services;

namespace Saldo.Presentation.Services;

/// <summary>One step of a page's guide: the part it points at (a <c>Guide.Key</c>), a title and a sentence or two. English; translated when shown.</summary>
/// <param name="TouchBody">The same in a finger's words, where <paramref name="Body"/> speaks of a mouse or a keyboard: shown on a touch screen.</param>
public sealed record GuideStep(string Target, string Title, string Body, string? TouchBody = null)
{
    /// <summary>What the step says on this screen.</summary>
    public string BodyFor(bool touch) => touch && TouchBody is not null ? TouchBody : Body;
}

/// <summary>
/// The short guides each page shows the first time it is opened, and again on request from
/// Settings → Getting started. Pages are keyed by name ("Ledger"); a step's target is the
/// <c>controls:Guide.Key</c> on the element it points at. Seen guides are remembered as
/// <c>Guide.Seen.&lt;page&gt;</c>; <c>Guide.Enabled</c> turns them all off.
/// </summary>
public sealed class Guides(ISettingsService settings)
{
    public static IReadOnlyDictionary<string, IReadOnlyList<GuideStep>> Pages { get; } = new Dictionary<string, IReadOnlyList<GuideStep>>
    {
        ["Ledger"] =
        [
            new("ledger.periods", "Pick a period",
                "Week, Month and Year show the past seven days, month and year up to today; the date field beside them picks another day to end on. Lifetime shows everything."),
            new("ledger.add", "Add what you earn and spend",
                "Every entry has a date, an amount and a category. Save and add another keeps the date and category for the next receipt."),
            new("ledger.totals", "Income, expense and what is left",
                "For the period shown, and for the filter when one is set."),
            new("ledger.running", "Your running total",
                "One line from your very first entry. Hover over it to read the balance on any day.",
                "One line from your very first entry. Slide a finger along it to read the balance on any day."),
            new("ledger.start", "Where it starts",
                "Your starting balance, balance checks and the scale are here. A starting balance is what you had saved when you started: the line starts from it instead of from zero, and no other figure counts it."),
            new("ledger.filter", "Narrow it down",
                "Filter by category, type, amount or one-off purchases."),
            new("ledger.entries", "Change or remove",
                "Double-click an entry to change it. A deleted entry can be brought back with Undo for a few seconds.",
                "Tap an entry to change it. A deleted entry can be brought back with Undo for a few seconds."),
        ],
        ["Analytics"] =
        [
            new("analytics.filters", "One filter for the whole page",
                "Year and Group by drive the table and every chart below it. Search for a shop or a word, and every figure counts only what matches."),
            new("analytics.pivot", "Categories against time",
                "The arrow beside a category shows its subcategories. Double-click an amount to see the entries behind it; Backspace brings you back.",
                "The arrow beside a category shows its subcategories. Double-tap an amount to see the entries behind it; Back brings you back."),
            new("analytics.charts", "See the shape of it",
                "Cash flow, where money went and where it came from, and each category on its own scale."),
        ],
        ["Investments"] =
        [
            new("investments.scope", "Investment, Pension or both",
                "Each broker, fund or pension scheme is a subcategory of Investment or Pension. Add them in Settings, Categories."),
            new("investments.figures", "Paid in against worth",
                "What you put in, what it is worth now, and the gain."),
            new("investments.chart", "The past, and three possible futures",
                "Up to today from your valuations; after today, estimates at the rates you set. Suggest from my history fills them in from your own record."),
            new("investments.valuations", "Tell Saldo what it is worth",
                "Add a valuation from a statement now and then. Saldo only knows the worth you enter."),
        ],
        ["Debt"] =
        [
            new("debt.scope", "One debt, or all of them",
                "Each debt is a subcategory of Debt: a student loan, a car loan, a mortgage. Add one with + Add debt."),
            new("debt.figures", "What you owe, and what it cost",
                "What is owed now, what you have repaid, and what went to interest and fees."),
            new("debt.chart", "What is owed, falling",
                "Up to today from your balance updates and repayments; after today, an estimate of when it is paid off. Try paying a little more each month."),
            new("debt.balances", "Repayments are entries",
                "Pay off a debt in the Ledger: an expense in Debt, with the debt chosen. A balance update from the lender's statement adds interest and fees."),
        ],
        ["EmergencyFund"] =
        [
            new("fund.choices", "How many months?",
                "Choose how many months the fund should cover, and whether one-off purchases count."),
            new("fund.figure", "What to set aside",
                "Worked out from your own spending: what a buffer should hold."),
            new("fund.saved", "What you have saved",
                "A guess from your Ledger: your starting balance, plus what came in minus what went out. Set against the fund, it shows how many of your months it would cover."),
            new("fund.rate", "Looking ahead",
                "When the fund is reached at this pace, from what is left over in an average month. Add your savings rate to count its interest too: an estimate, never added to what is saved."),
            new("fund.breakdown", "Where the number comes from",
                "Which spending counts and which is left out."),
        ],
        ["Settings"] =
        [
            new("settings.tabs", "Settings",
                "General holds the look, language and currency. Categories is where categories and subcategories live. Data has the backups, Google Drive, import and export. Help has these guides."),
            new("settings.appearance", "Make it yours",
                "Light, Dark (true black) or Midnight, and the language Saldo speaks."),
            new("settings.formats", "Amounts and dates",
                "Your currency and how numbers and dates are written. Changes show in the preview and apply on Save."),
        ],
    };

    private HashSet<string>? _seen;
    private bool _enabled = true;

    public bool Enabled => _enabled;

    public async Task LoadAsync()
    {
        _enabled = await settings.GetAsync(SettingKeys.GuidesEnabled, true);
        _seen = [];
        foreach (var page in Pages.Keys)
        {
            if (await settings.GetAsync(SettingKeys.GuideSeenPrefix + page, false))
            {
                _seen.Add(page);
            }
        }
    }

    /// <summary>Whether <paramref name="page"/> should show its guide on its own: guides on, and not seen yet.</summary>
    public bool ShouldShow(string page) => _enabled && _seen is not null && !_seen.Contains(page) && Pages.ContainsKey(page);

    public async Task MarkSeenAsync(string page)
    {
        _seen?.Add(page);
        await settings.SetAsync(SettingKeys.GuideSeenPrefix + page, true);
    }

    public async Task SetEnabledAsync(bool enabled)
    {
        _enabled = enabled;
        await settings.SetAsync(SettingKeys.GuidesEnabled, enabled);
    }
}
