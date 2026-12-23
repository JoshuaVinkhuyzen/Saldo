using Saldo.Core.Entities;
using Saldo.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace Saldo.Core.Data;

public class SaldoDbContext(DbContextOptions<SaldoDbContext> options, IDateTimeProvider? clock = null) : DbContext(options)
{
    private const string HoldingKeyColumn = "HoldingKey";

    public DbSet<Entry> Entries => Set<Entry>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<Subcategory> Subcategories => Set<Subcategory>();

    public DbSet<PortfolioValuation> PortfolioValuations => Set<PortfolioValuation>();

    public DbSet<AppSetting> AppSettings => Set<AppSetting>();

    /// <summary>The ledger's starting balance: one row at most. See <see cref="StartingBalance"/>.</summary>
    public DbSet<StartingBalance> StartingBalances => Set<StartingBalance>();

    /// <summary>"On this date all my money together is € X": the running total follows each from its day. See <see cref="BalanceCheck"/>.</summary>
    public DbSet<BalanceCheck> BalanceChecks => Set<BalanceCheck>();

    /// <summary>Rows removed for good; see <see cref="DeletedRecord"/>.</summary>
    public DbSet<DeletedRecord> DeletedRecords => Set<DeletedRecord>();

    /// <summary>The imports that can still be undone, and what each did; see <see cref="ImportBatch"/>.</summary>
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();

    public DbSet<ImportedRow> ImportedRows => Set<ImportedRow>();

    /// <summary>This device's place in sync, and what it knew at the last one; see <see cref="Cloud.Sync.SyncService"/>.</summary>
    public DbSet<SyncState> SyncStates => Set<SyncState>();

    public DbSet<SyncRow> SyncRows => Set<SyncRow>();

    public DbSet<SyncDevice> SyncDevices => Set<SyncDevice>();

    public DbSet<SyncConflict> SyncConflicts => Set<SyncConflict>();

    /// <summary>
    /// Set while sync writes what another device holds: every row keeps the change stamp it came
    /// with, and sync notes its own removals (with the other device's time), so nothing here is
    /// stamped or noted on save.
    /// </summary>
    public bool ApplyingSync { get; set; }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        Stamp();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Stamp();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// Keeps every row's identity and change stamp in order, in the one place all writes pass:
    /// a new row gets its <see cref="ISyncable.Uid"/>, a changed row a fresh
    /// <see cref="ISyncable.ModifiedUtc"/> (unless the service set one itself), and a row deleted
    /// for good leaves a <see cref="DeletedRecord"/> behind.
    /// </summary>
    private void Stamp()
    {
        if (ApplyingSync)
        {
            return;
        }

        var now = clock?.UtcNow ?? DateTime.UtcNow;

        foreach (var entry in ChangeTracker.Entries().ToList())
        {
            switch (entry.Entity)
            {
                case ISyncable row when entry.State == EntityState.Added:
                    if (row.Uid == Guid.Empty)
                    {
                        row.Uid = Guid.NewGuid();
                    }

                    if (row.ModifiedUtc == default)
                    {
                        row.ModifiedUtc = now;
                    }

                    break;

                case ISyncable row when entry.State == EntityState.Modified:
                    if (!entry.Property(nameof(ISyncable.ModifiedUtc)).IsModified)
                    {
                        row.ModifiedUtc = now;
                    }

                    break;

                case ISyncable row when entry.State == EntityState.Deleted:
                    DeletedRecords.Add(new DeletedRecord
                    {
                        Uid = row.Uid,
                        Kind = entry.Metadata.GetTableName() ?? entry.Metadata.ClrType.Name,
                        DeletedUtc = now,
                    });
                    break;

                case AppSetting setting when entry.State is EntityState.Added or EntityState.Modified:
                    setting.ModifiedUtc = now;
                    break;
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Category>(entity =>
        {
            entity.Property(t => t.Name).IsRequired();
            entity.HasIndex(t => t.Name).IsUnique();
            entity.HasIndex(t => t.Uid).IsUnique();
            entity.Property(t => t.Color).IsRequired().HasMaxLength(7);
        });

        modelBuilder.Entity<Subcategory>(entity =>
        {
            entity.Property(s => s.Name).IsRequired();
            // Unique within its parent only: "Other" may sit under both Food and Travel.
            entity.HasIndex(s => new { s.CategoryId, s.Name }).IsUnique();
            entity.HasIndex(s => s.Uid).IsUnique();
            entity.HasOne(s => s.Category)
                .WithMany(c => c.Subcategories)
                .HasForeignKey(s => s.CategoryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Entry>(entity =>
        {
            entity.Ignore(e => e.SignedAmount);
            entity.HasIndex(e => e.Date);
            entity.HasIndex(e => e.CategoryId);
            entity.HasIndex(e => e.SubcategoryId);
            entity.HasIndex(e => e.Uid).IsUnique();
            entity.HasOne(e => e.Category)
                .WithMany(t => t.Entries)
                .HasForeignKey(e => e.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.Subcategory)
                .WithMany(s => s.Entries)
                .HasForeignKey(e => e.SubcategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            // Normal queries never see soft-deleted rows; IgnoreQueryFilters() reaches them (Undo, purge).
            entity.HasQueryFilter(e => !e.IsDeleted);
        });

        modelBuilder.Entity<PortfolioValuation>(entity =>
        {
            // One snapshot per holding per day. SQLite treats NULLs as distinct in an index, so an
            // index on SubcategoryId would let a category's loose money be valued twice on one
            // day. HoldingKey is a column the database computes itself — the subcategory, or 0 for
            // none — and that is what the unique index is on.
            entity.Property<int>(HoldingKeyColumn)
                .HasComputedColumnSql("IFNULL(\"SubcategoryId\", 0)", stored: false);
            entity.HasIndex(nameof(PortfolioValuation.CategoryId), HoldingKeyColumn, nameof(PortfolioValuation.Date)).IsUnique();
            entity.HasIndex(v => v.Uid).IsUnique();
            entity.HasOne(v => v.Subcategory)
                .WithMany()
                .HasForeignKey(v => v.SubcategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(v => v.Category)
                .WithMany(t => t.Valuations)
                .HasForeignKey(v => v.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<StartingBalance>(entity =>
        {
            entity.HasIndex(b => b.Uid).IsUnique();
        });

        modelBuilder.Entity<BalanceCheck>(entity =>
        {
            entity.HasIndex(c => c.Uid).IsUnique();

            // One per day: saving another on a day that has one replaces it.
            entity.HasIndex(c => c.Date).IsUnique();
        });

        modelBuilder.Entity<AppSetting>(entity =>
        {
            entity.HasKey(s => s.Key);
        });

        modelBuilder.Entity<DeletedRecord>(entity =>
        {
            entity.Property(d => d.Kind).IsRequired();
            entity.HasIndex(d => d.Uid);
        });

        modelBuilder.Entity<ImportBatch>(entity =>
        {
            entity.Property(b => b.FileName).IsRequired();
            entity.HasMany(b => b.Rows)
                .WithOne(r => r.Batch)
                .HasForeignKey(r => r.BatchId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SyncRow>(entity =>
        {
            entity.HasKey(r => new { r.Table, r.Key });
        });

        modelBuilder.Entity<SyncDevice>(entity =>
        {
            entity.HasKey(d => d.DeviceId);
        });

        modelBuilder.Entity<SyncConflict>(entity =>
        {
            entity.Property(c => c.Table).IsRequired();
            entity.Property(c => c.RowKey).IsRequired();
        });

        modelBuilder.Entity<ImportedRow>(entity =>
        {
            entity.Property(r => r.Table).IsRequired();
            entity.Property(r => r.RowKey).IsRequired();
            entity.HasIndex(r => new { r.Table, r.RowKey });
        });
    }
}
