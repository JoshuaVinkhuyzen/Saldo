namespace Saldo.Presentation.ViewModels;

/// <summary>
/// Settings → Help → Updates (0.5.0): the switch and "Check for updates". The work is in
/// <see cref="UpdatesViewModel"/>, which the notice over the shell uses too.
/// </summary>
public partial class SettingsViewModel
{
    /// <summary>
    /// The update check, as the Help card shows it. Null only where a test builds the page without one,
    /// in which case the card has nothing to show.
    /// </summary>
    public UpdatesViewModel? Updates { get; private init; }

    private Task ShowUpdatesAsync() => Updates?.LoadAsync() ?? Task.CompletedTask;
}
