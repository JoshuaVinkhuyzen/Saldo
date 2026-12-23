namespace Saldo.Presentation.ViewModels;

/// <summary>
/// The Ledger's periods. Week, Month and Year are the past one (0.6.0, feedback-2026-11-27): the
/// seven days, the month or the twelve months up to and including a day, today unless another is
/// picked, so early in a month the page is never nearly empty. Day was dropped then: it was hardly
/// used, and one pill fewer leaves the row less crowded. Never stored, so the values may change.
/// </summary>
public enum DateRangePreset
{
    Week,
    Month,
    Year,

    /// <summary>Everything ever recorded. The cumulative chart's natural setting.</summary>
    Lifetime,
    Custom,
}
