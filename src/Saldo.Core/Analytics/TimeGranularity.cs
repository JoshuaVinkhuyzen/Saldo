namespace Saldo.Core.Analytics;

/// <summary>How a time axis is bucketed — the pivot's columns and the cash-flow chart's zoom.</summary>
public enum TimeGranularity
{
    Week,
    Month,
    Quarter,
    Year,
}
