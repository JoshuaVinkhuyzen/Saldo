namespace Saldo.Core.Services;

public interface ISettingsService
{
    Task<string?> GetAsync(string key, CancellationToken ct = default);

    Task SetAsync(string key, string value, CancellationToken ct = default);

    Task<T> GetAsync<T>(string key, T defaultValue, CancellationToken ct = default) where T : IParsable<T>;

    Task SetAsync<T>(string key, T value, CancellationToken ct = default) where T : notnull;

    /// <summary>Every stored setting whose key starts with <paramref name="keyPrefix"/>, in one read.</summary>
    Task<IReadOnlyDictionary<string, string>> GetAllAsync(string keyPrefix, CancellationToken ct = default);

    /// <summary>
    /// Several settings in one write: all are stored, or none. Use it whenever values belong
    /// together, so a crash cannot leave half of a set behind.
    /// </summary>
    Task SetManyAsync(IReadOnlyDictionary<string, string> values, CancellationToken ct = default);
}
