using Saldo.Core.Analytics;
using Saldo.Core.Data;
using Saldo.Core.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Saldo.Core.Tests.TestSupport;

/// <summary>
/// Provisions a fresh, migrated SQLite database in its own temp directory for one test class
/// instance, with a clock the test controls and the services wired to both.
/// </summary>
public sealed class SqliteTestDatabase : IDisposable
{
    /// <summary>"Today" unless a test says otherwise.</summary>
    public static readonly DateOnly DefaultToday = new(2026, 6, 15);

    private readonly ServiceProvider _serviceProvider;

    public string TempDirectory { get; }

    public AppPathsOptions Paths { get; }

    public string DatabaseFilePath => Paths.DatabaseFilePath;

    public IDbContextFactory<SaldoDbContext> ContextFactory { get; }

    public FakeDateTimeProvider Clock { get; } = new(DefaultToday);

    public SqliteTestDatabase()
    {
        TempDirectory = Path.Combine(Path.GetTempPath(), "SaldoTests_" + Guid.NewGuid());
        Directory.CreateDirectory(TempDirectory);
        Paths = AppPathsOptions.In(TempDirectory);

        var services = new ServiceCollection();
        services.AddSingleton<IDateTimeProvider>(Clock);

        // Not pooled: nothing keeps the file open after a context is disposed, so the temp folder
        // can be deleted and test classes cannot disturb each other through a shared pool.
        services.AddDbContextFactory<SaldoDbContext>(options => options.UseSqlite(Paths.ConnectionString + ";Pooling=False"));
        _serviceProvider = services.BuildServiceProvider();
        ContextFactory = _serviceProvider.GetRequiredService<IDbContextFactory<SaldoDbContext>>();

        using var context = ContextFactory.CreateDbContext();
        context.Database.Migrate();
    }

    public EntryService Entries => new(ContextFactory, Clock);

    public CategoryService Categories => new(ContextFactory, Clock);

    public SettingsService Settings => new(ContextFactory);

    public InvestmentService Investments => new(ContextFactory, Clock);

    public DebtService Debts => new(ContextFactory, Categories, Clock);

    public AnalyticsService Analytics => new(ContextFactory);

    public EmergencyFundService EmergencyFund => new(ContextFactory, Settings, Clock);

    public BackupService Backups => new(ContextFactory, Paths, Clock);

    public StartingBalanceService StartingBalance => new(ContextFactory, Clock);

    public BalanceCheckService BalanceChecks => new(ContextFactory, Clock);

    public void Dispose()
    {
        _serviceProvider.Dispose();
        Directory.Delete(TempDirectory, recursive: true);
    }
}
