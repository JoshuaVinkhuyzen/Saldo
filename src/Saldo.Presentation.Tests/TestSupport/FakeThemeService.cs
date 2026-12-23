using Saldo.Presentation.Services;

namespace Saldo.Presentation.Tests.TestSupport;

/// <summary>A theme that is only remembered: nothing is painted.</summary>
public sealed class FakeThemeService : IThemeService
{
    public AppTheme Current { get; private set; } = AppTheme.Light;

    /// <summary>Every theme that was applied, in order.</summary>
    public List<AppTheme> Applied { get; } = [];

    public void Apply(AppTheme theme)
    {
        Current = theme;
        Applied.Add(theme);
    }
}
