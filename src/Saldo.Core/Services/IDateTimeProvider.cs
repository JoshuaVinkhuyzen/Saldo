namespace Saldo.Core.Services;

/// <summary>Injectable "now" so date-range and emergency-fund logic stays unit-testable.</summary>
public interface IDateTimeProvider
{
    DateOnly Today { get; }

    DateTime UtcNow { get; }
}
