using CommunityToolkit.Mvvm.Input;

namespace Saldo.Presentation.ViewModels;

/// <summary>Settings → Help → Report a bug (0.6.0): the dialog that fills in a GitHub issue (<see cref="BugReportViewModel"/>).</summary>
public partial class SettingsViewModel
{
    [RelayCommand]
    private Task ReportBugAsync() => _dialogs.ShowAsync(new BugReportViewModel(_platform, _log, _reporter));
}
