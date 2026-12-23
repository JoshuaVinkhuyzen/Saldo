using System.Globalization;
using Saldo.Core.Data;
using Saldo.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Saldo.Core.Services;

public class SettingsService(IDbContextFactory<SaldoDbContext> dbContextFactory) : ISettingsService
{
    public async Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        return await context.AppSettings.AsNoTracking()
            .Where(s => s.Key == key)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);
    }

    public Task SetAsync(string key, string value, CancellationToken ct = default) =>
        SetManyAsync(new Dictionary<string, string> { [key] = value }, ct);

    public async Task<T> GetAsync<T>(string key, T defaultValue, CancellationToken ct = default) where T : IParsable<T>
    {
        var raw = await GetAsync(key, ct);
        return Parse(raw, defaultValue);
    }

    public Task SetAsync<T>(string key, T value, CancellationToken ct = default) where T : notnull =>
        SetAsync(key, ToText(value), ct);

    public async Task<IReadOnlyDictionary<string, string>> GetAllAsync(string keyPrefix, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        return await context.AppSettings.AsNoTracking()
            .Where(s => s.Key.StartsWith(keyPrefix))
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);
    }

    public async Task SetManyAsync(IReadOnlyDictionary<string, string> values, CancellationToken ct = default)
    {
        await Background.Hop();
        if (values.Count == 0)
        {
            return;
        }

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var keys = values.Keys.ToList();
        var existing = await context.AppSettings.Where(s => keys.Contains(s.Key)).ToDictionaryAsync(s => s.Key, ct);

        foreach (var (key, value) in values)
        {
            if (existing.TryGetValue(key, out var setting))
            {
                // Unchanged values are left alone, so their change stamp keeps meaning something.
                if (setting.Value != value)
                {
                    setting.Value = value;
                }
            }
            else
            {
                context.AppSettings.Add(new AppSetting { Key = key, Value = value });
            }
        }

        // One SaveChanges is one transaction.
        await context.SaveChangesAsync(ct);
    }

    /// <summary>How a value is written to the store: culture-independent, so it reads back anywhere.</summary>
    public static string ToText<T>(T value) where T : notnull =>
        Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>Reads a stored value back; a missing or unreadable one gives <paramref name="defaultValue"/>.</summary>
    public static T Parse<T>(string? raw, T defaultValue) where T : IParsable<T> =>
        raw is not null && T.TryParse(raw, CultureInfo.InvariantCulture, out var parsed) ? parsed : defaultValue;
}
