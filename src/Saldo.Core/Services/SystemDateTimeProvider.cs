namespace Saldo.Core.Services;

public class SystemDateTimeProvider : IDateTimeProvider
{
    public DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    public DateTime UtcNow => DateTime.UtcNow;
}
