using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Saldo.Core.Data;

/// <summary>Lets `dotnet ef migrations` run against this project without needing the WPF app as startup project.</summary>
public class SaldoDbContextFactory : IDesignTimeDbContextFactory<SaldoDbContext>
{
    public SaldoDbContext CreateDbContext(string[] args)
    {
        Directory.CreateDirectory(AppPaths.AppDataDirectory);
        var optionsBuilder = new DbContextOptionsBuilder<SaldoDbContext>();
        optionsBuilder.UseSqlite($"Data Source={AppPaths.DatabaseFilePath}");
        return new SaldoDbContext(optionsBuilder.Options);
    }
}
