using Saldo.Core.Services;

namespace Saldo.Core.Tests.TestSupport;

/// <summary>A clock a test sets: "today" is whatever the test says, never the day the test happens to run on.</summary>
public class FakeDateTimeProvider(DateOnly today) : IDateTimeProvider
{
    private DateTime? _utcNow;

    public DateOnly Today { get; set; } = today;

    /// <summary>Noon on <see cref="Today"/> unless set.</summary>
    public DateTime UtcNow
    {
        get => _utcNow ?? Today.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);
        set => _utcNow = value;
    }
}
