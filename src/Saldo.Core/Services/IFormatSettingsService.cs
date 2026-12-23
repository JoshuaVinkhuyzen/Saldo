using Saldo.Core.Formatting;

namespace Saldo.Core.Services;

/// <summary>Reads and writes <see cref="FormatSettings"/>, one stored key per part.</summary>
public interface IFormatSettingsService
{
    /// <summary>The stored settings; any part never saved keeps its default.</summary>
    Task<FormatSettings> LoadAsync(CancellationToken ct = default);

    /// <summary>
    /// The stored settings, or null when none were ever saved — a new database, where the caller
    /// may want to start from the device's region instead (<see cref="FormatSettings.FromCulture"/>).
    /// </summary>
    Task<FormatSettings?> LoadStoredAsync(CancellationToken ct = default);

    /// <summary>Validates, then stores every part in one write. Throws <see cref="UserErrorException"/> when invalid.</summary>
    Task SaveAsync(FormatSettings settings, CancellationToken ct = default);
}
