using System.Globalization;

namespace Saldo.Core.Safety;

/// <summary>
/// Writes an inventory as plain text, the same way every time, so two reports can be set side by
/// side: tables and their counts, settings, sums per category and year, and the figures as of a
/// date. Amounts are written with a dot and two or more decimals, whatever the user's formats.
/// Row-by-row differences come from <see cref="InventoryComparison"/>, not from this text.
/// </summary>
public static class InventoryReport
{
    public static void Write(TextWriter output, DatabaseInventory inventory, RowFigures rows, ServiceFigures? services, bool withSettings = true)
    {
        output.WriteLine($"Saldo database: {inventory.Path}");
        output.WriteLine($"Migrations: {inventory.Migrations.Count}, the last {inventory.Migrations.LastOrDefault() ?? "(none)"}");
        output.WriteLine();

        output.WriteLine("Rows per table");
        foreach (var table in inventory.Tables.Values)
        {
            output.WriteLine($"  {table.Name,-22}{table.Count,8}");
        }

        if (withSettings)
        {
            output.WriteLine();
            output.WriteLine("Settings");
            foreach (var (key, value) in inventory.Settings.OrderBy(s => s.Key, StringComparer.Ordinal))
            {
                output.WriteLine($"  {key} = {value}");
            }
        }

        output.WriteLine();
        output.WriteLine("Income and expense per category and year (entries not deleted, opening balances included)");
        foreach (var sum in rows.SumsByCategoryYear)
        {
            output.WriteLine($"  {sum.Category,-24}{sum.Year,6}  in {Money(sum.Income),14}  out {Money(sum.Expense),14}");
        }

        output.WriteLine();
        output.WriteLine($"From the rows, as of {Date(rows.AsOf)}");
        output.WriteLine($"  starting balance        {(rows.StartingBalance is { } start ? Money(start) : "none"),14}");
        if (rows.BalanceChecks > 0)
        {
            var latest = rows.LatestCheck is { } check ? $"{Money(check.Amount)} on {Date(check.Date)}" : "none yet";
            output.WriteLine($"  balance checks          {rows.BalanceChecks,14}  (latest counted from: {latest})");
        }

        output.WriteLine($"  running total           {Money(rows.RunningTotal),14}");
        foreach (var holding in rows.PaidIn)
        {
            output.WriteLine($"  paid in: {holding.Holding,-30}{Money(holding.PaidIn),14}");
        }

        output.WriteLine();
        if (services is null)
        {
            output.WriteLine("Through Saldo's services: not available (this build reads the database only at its own schema)");
            return;
        }

        output.WriteLine($"Through Saldo's services, as of {Date(services.AsOf)}");
        output.WriteLine($"  running total           {Money(services.RunningTotal),14}");
        output.WriteLine($"  emergency fund          {services.FundMonths} months, one-offs {(services.FundCountsOneOffs ? "counted" : "left out")}");
        output.WriteLine($"  average month           {Money(services.AverageMonth),14}");
        output.WriteLine($"  target                  {Money(services.FundTarget),14}");
        output.WriteLine($"  saved, by Saldo's count {Money(services.Saved),14}");
        foreach (var holding in services.Holdings)
        {
            output.WriteLine($"  holding: {holding.Holding,-30} paid in {Money(holding.PaidIn),14}  worth {Money(holding.Worth),14}");
        }

        foreach (var debt in services.Debts)
        {
            output.WriteLine($"  debt: {debt.Debt,-33} owed {Money(debt.Owed),14}");
        }
    }

    /// <summary>The differences, where and what, without values unless asked: <paramref name="withValues"/> prints them too.</summary>
    public static void WriteDifferences(TextWriter output, IReadOnlyList<InventoryDifference> differences, bool withValues)
    {
        if (differences.Count == 0)
        {
            output.WriteLine("No differences: every table, row and value came through as it was.");
            return;
        }

        output.WriteLine($"{differences.Count} difference(s):");
        foreach (var difference in differences)
        {
            output.WriteLine(withValues && (difference.Before is not null || difference.After is not null)
                ? $"  {difference}  [{difference.Before ?? "null"} -> {difference.After ?? "null"}]"
                : $"  {difference}");
        }
    }

    private static string Money(decimal value) => value.ToString("#,0.00##", CultureInfo.InvariantCulture);

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
