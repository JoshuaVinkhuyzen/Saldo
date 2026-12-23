#:project ../src/Saldo.Core/Saldo.Core.csproj
#:property PublishAot=false

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Saldo.Core.Data;
using Saldo.Core.Safety;
using Saldo.Core.Services;

// The inventory of a Saldo database, read-only: what it holds and what the pages would show.
// For the release gate: take a consistent copy of the real data, report it, upgrade the copy,
// and compare the two. See tools/README.md.
//
//   dotnet run inventory.cs -- report <file.db> [--as-of yyyy-MM-dd]
//   dotnet run inventory.cs -- compare <before.db> <after.db> [--as-of yyyy-MM-dd] [--values]
//   dotnet run inventory.cs -- upgrade <folder>\saldo.db
//
// report and compare never open a file for writing. upgrade updates the copy it is given, as
// Saldo's start does (the checked backup, then the migrations), and nothing else: none of the
// start's housekeeping. Every command refuses Saldo's own data folder: make a copy first.

var asOf = DateOnly.FromDateTime(DateTime.Today);
var withValues = false;
var files = new List<string>();
for (var i = 1; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--as-of":
            asOf = DateOnly.ParseExact(args[++i], "yyyy-MM-dd");
            break;
        case "--values":
            withValues = true;
            break;
        default:
            files.Add(Path.GetFullPath(args[i]));
            break;
    }
}

var realFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Saldo");
if (files.Any(f => f.StartsWith(realFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
{
    Console.Error.WriteLine($"That file is in Saldo's own data folder ({realFolder}). Make a consistent, read-only copy first (SQLite's backup API) and point this at the copy.");
    return 2;
}

switch (args.FirstOrDefault())
{
    case "report" when files.Count == 1:
    {
        var inventory = DatabaseInventory.Read(files[0]);
        InventoryReport.Write(Console.Out, inventory, InventoryFigures.FromRows(inventory, asOf), await InventoryFigures.FromServicesAsync(files[0], asOf));
        return 0;
    }

    case "compare" when files.Count == 2:
    {
        var before = DatabaseInventory.Read(files[0]);
        var after = DatabaseInventory.Read(files[1]);
        var differences = InventoryComparison.Compare(before, after);

        Console.WriteLine($"Before: {files[0]} ({before.Migrations.Count} migrations)");
        Console.WriteLine($"After:  {files[1]} ({after.Migrations.Count} migrations)");
        Console.WriteLine();
        InventoryReport.WriteDifferences(Console.Out, differences, withValues);
        foreach (var (difference, change) in InventoryComparison.Intended(before, after))
        {
            Console.WriteLine($"  intended: {difference} — {change.Why} ({change.Migration})");
        }

        // The figures from the rows must agree to the cent; through the services too, where both can be read.
        var rowsBefore = InventoryFigures.FromRows(before, asOf);
        var rowsAfter = InventoryFigures.FromRows(after, asOf);
        var servicesBefore = await InventoryFigures.FromServicesAsync(files[0], asOf);
        var servicesAfter = await InventoryFigures.FromServicesAsync(files[1], asOf);
        var rowsAgree = Same(rowsBefore, rowsAfter);
        var servicesAgree = servicesBefore is null || servicesAfter is null || Same(servicesBefore, servicesAfter);

        Console.WriteLine();
        Console.WriteLine(rowsAgree ? "Figures from the rows: the same before and after." : "Figures from the rows: DIFFERENT (see the two reports below).");
        Console.WriteLine(servicesBefore is null || servicesAfter is null
            ? "Figures through the services: only the side this build can read is shown."
            : servicesAgree ? "Figures through the services: the same before and after." : "Figures through the services: DIFFERENT (see below).");

        Console.WriteLine();
        Console.WriteLine("==== Before");
        InventoryReport.Write(Console.Out, before, rowsBefore, servicesBefore, withSettings: false);
        Console.WriteLine();
        Console.WriteLine("==== After");
        InventoryReport.Write(Console.Out, after, rowsAfter, servicesAfter, withSettings: false);

        return differences.Count == 0 && rowsAgree && servicesAgree ? 0 : 1;
    }

    case "upgrade" when files.Count == 1:
    {
        // The update as SaldoStartup makes it: a before-update backup, checked, then the migrations.
        if (!string.Equals(Path.GetFileName(files[0]), "saldo.db", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Name the copy saldo.db, in a folder of its own: its backup goes into a Backups folder beside it.");
            return 2;
        }

        var paths = AppPathsOptions.In(Path.GetDirectoryName(files[0])!);
        var options = new DbContextOptionsBuilder<SaldoDbContext>().UseSqlite(paths.ConnectionString + ";Pooling=False").Options;
        var factory = new PlainFactory(options);
        await using (var context = factory.CreateDbContext())
        {
            var pending = (await context.Database.GetPendingMigrationsAsync()).ToList();
            Console.WriteLine(pending.Count == 0 ? "Nothing to update." : $"{pending.Count} migration(s) to apply: {string.Join(", ", pending)}");
            if (pending.Count == 0)
            {
                return 0;
            }
        }

        try
        {
            var backup = await new BackupService(factory, paths, new SystemDateTimeProvider()).BackUpBeforeUpdateAsync();
            Console.WriteLine($"Backup made and checked: {backup}");
        }
        catch (BackupNotGoodException ex)
        {
            Console.Error.WriteLine($"No update: {ex.Message}");
            return 1;
        }

        await using (var context = factory.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        SqliteConnection.ClearAllPools();
        Console.WriteLine("Updated.");
        return 0;
    }

    default:
        Console.Error.WriteLine("usage: dotnet run inventory.cs -- report <file.db> [--as-of yyyy-MM-dd]");
        Console.Error.WriteLine("       dotnet run inventory.cs -- compare <before.db> <after.db> [--as-of yyyy-MM-dd] [--values]");
        Console.Error.WriteLine("       dotnet run inventory.cs -- upgrade <folder>/saldo.db");
        return 2;
}

static bool Same<T>(T a, T b) => System.Text.Json.JsonSerializer.Serialize(a) == System.Text.Json.JsonSerializer.Serialize(b);

internal sealed class PlainFactory(DbContextOptions<SaldoDbContext> options) : IDbContextFactory<SaldoDbContext>
{
    public SaldoDbContext CreateDbContext() => new(options);
}
