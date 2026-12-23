using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saldo.Core;
using Saldo.Core.Diagnostics;
using Saldo.Core.Feedback;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// Settings → Help → Report a bug (0.6.0): a title, what happened, how to make it happen again and
/// what was expected, with Saldo's version and system and (when ticked) the last lines of the log.
/// <list type="bullet">
/// <item><b>Send</b> (when Saldo knows its relay, <see cref="ReportRelay"/>): the report becomes a
/// public GitHub issue without leaving Saldo, and with no GitHub account (Joshua, 2026-12-07). The
/// dialog then says which issue it is.</item>
/// <item><b>Open on GitHub</b>: GitHub's "New issue" page in the browser, filled in; the person
/// presses Submit there, with their own account. The only way when there is no relay, and the
/// way round a relay that can't be reached.</item>
/// </list>
/// </summary>
public partial class BugReportViewModel : ObservableObject, IClosableDialog
{
    private readonly IPlatformService _platform;
    private readonly ILog _log;

    public event EventHandler<bool>? RequestClose;

    private readonly BugReporting? _sender;

    public BugReportViewModel(IPlatformService platform, ILog log, BugReporting? sender = null)
    {
        _platform = platform;
        _log = log;
        _sender = sender;
        About =
        [
            $"Saldo {platform.Version}",
            platform.SystemDescription,
            $"Language: {Loc.Current.EnglishName}",
        ];
    }

    /// <summary>What Saldo adds about itself and the device, shown in the dialog before it goes.</summary>
    public IReadOnlyList<string> About { get; }

    /// <summary>"Also added: Saldo 0.6.0 · Windows … · Language: Dutch", under the fields.</summary>
    public string AboutText => Loc.F("Also added: {0}", string.Join(" · ", About));

    /// <summary>Whether the report can go from inside Saldo; otherwise only "Open on GitHub" is offered.</summary>
    public bool CanSendFromSaldo => _sender is not null;

    /// <summary>What the dialog says under its title: how the report goes, and that anyone can read it.</summary>
    public string Intro => CanSendFromSaldo
        ? Loc.T("Send puts your report on GitHub as a new issue, without leaving Saldo, and you don't need a GitHub account. Anyone can read the issue, so leave out amounts and names.")
        : Loc.T("This opens a new issue on GitHub in your browser, filled in with what you write here. Nothing is sent until you press Submit there, and you need a GitHub account. Anyone can read the issue, so leave out amounts and names.");

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenOnGitHubCommand), nameof(SendCommand))]
    private string _title = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenOnGitHubCommand), nameof(SendCommand))]
    private string _whatHappened = string.Empty;

    /// <summary>While the report is on its way: the buttons wait.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenOnGitHubCommand), nameof(SendCommand))]
    private bool _isSending;

    /// <summary>The report went: the dialog shows <see cref="SentText"/> in place of the fields.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing))]
    private bool _isSent;

    public bool IsEditing => !IsSent;

    /// <summary>"Thank you. Your report is issue #12 on GitHub."</summary>
    [ObservableProperty]
    private string? _sentText;

    /// <summary>The issue's page once sent, for "See it on GitHub"; null hides that button.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenIssueCommand))]
    private Uri? _issuePage;

    [ObservableProperty]
    private string _steps = string.Empty;

    [ObservableProperty]
    private string _expected = string.Empty;

    /// <summary>Whether the last lines of the log go along. On: the log holds no amounts or names, and the page shows it before anything is sent.</summary>
    [ObservableProperty]
    private bool _includeLog = true;

    [ObservableProperty]
    private string? _errorMessage;

    /// <summary>The link last opened, for the tests and for "copy it yourself" should the browser not open.</summary>
    public Uri? Link { get; private set; }

    private bool CanOpen() => !IsSending && !string.IsNullOrWhiteSpace(Title) && !string.IsNullOrWhiteSpace(WhatHappened);

    private bool CanSend() => CanSendFromSaldo && CanOpen();

    /// <summary>The report as it would go, with the log read now.</summary>
    public async Task<BugReport> ReportAsync()
    {
        await Background.Hop();
        var log = IncludeLog ? IssueLink.ReadLogTail(_log.FilePath) : null;
        return new BugReport(Title, WhatHappened, Steps, Expected, About, log is { Count: > 0 } ? log : null);
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task OpenOnGitHubAsync()
    {
        ErrorMessage = null;
        try
        {
            Link = IssueLink.For(await ReportAsync());
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
            return;
        }

        if (_platform.OpenUrl(Link.AbsoluteUri))
        {
            RequestClose?.Invoke(this, true);
        }
        else
        {
            ErrorMessage = Loc.F("Saldo couldn't open your browser. You can file the report yourself at {0}.", IssueLink.NewIssuePage);
        }
    }

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        ErrorMessage = null;
        IsSending = true;
        try
        {
            var result = await _sender!.SendAsync(await ReportAsync(), _platform.Version);
            switch (result.Outcome)
            {
                case SendOutcome.Sent:
                    IssuePage = result.Link;
                    SentText = result.Number is { } number
                        ? Loc.F("Thank you. Your report is issue #{0} on GitHub.", number)
                        : Loc.T("Thank you. Your report is on GitHub.");
                    IsSent = true;
                    break;
                case SendOutcome.Queued:
                    // Offline (or the relay busy): kept on this device, to go by itself (Joshua, 2026-12-07).
                    IssuePage = null;
                    SentText = Loc.T("You're offline, so Saldo kept your report on this device. It goes to GitHub by itself the next time Saldo starts with a connection.");
                    IsSent = true;
                    break;
                default:
                    ErrorMessage = Loc.T("The report couldn't be sent just now. You can open it on GitHub instead.");
                    break;
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
        finally
        {
            IsSending = false;
        }
    }

    private bool CanOpenIssue() => IssuePage is not null;

    [RelayCommand(CanExecute = nameof(CanOpenIssue))]
    private void OpenIssue() => _platform.OpenUrl(IssuePage!.AbsoluteUri);

    [RelayCommand]
    private void Close() => RequestClose?.Invoke(this, true);

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(this, false);
}
