using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saldo.Core;
using Saldo.Core.Cloud;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

/// <summary>What the passphrase dialog is for.</summary>
public enum PassphraseMode
{
    /// <summary>The first one: nothing of Saldo's is in the cloud yet.</summary>
    New,

    /// <summary>The cloud has backups already: type the passphrase they were made with.</summary>
    Existing,

    /// <summary>A new passphrase in place of the current one; the backups are locked again.</summary>
    Change,

    /// <summary>The passphrase is forgotten: a new one, and the old backups stay unreadable.</summary>
    StartOver,
}

/// <summary>
/// The passphrase the cloud backups are locked with (0.5.0, a prototype for Joshua to try). It is
/// set once and typed once per device. Setting one says plainly, and asks the user to confirm,
/// that a lost passphrase means a cloud backup nobody can read, not even Saldo; the data on the
/// device is not affected. "I've forgotten it" leads to a new one, with the price said.
/// </summary>
public partial class CloudPassphraseViewModel : ObservableObject, IClosableDialog
{
    private readonly CloudBackupService _cloud;

    public CloudPassphraseViewModel(CloudBackupService cloud, PassphraseMode mode)
    {
        _cloud = cloud;
        _mode = mode;
    }

    public event EventHandler<bool>? RequestClose;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Explanation), nameof(ConfirmText), nameof(IsNew), nameof(CanForget))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private PassphraseMode _mode;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private string _passphrase = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private string _repeat = string.Empty;

    /// <summary>"I understand that a lost passphrase means a backup nobody can read": needed for a new one.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private bool _understood;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand), nameof(ForgotCommand))]
    private bool _isBusy;

    /// <summary>What is happening while busy: the key being made, or backups being locked again.</summary>
    [ObservableProperty]
    private string? _busyText;

    /// <summary>A passphrase is being chosen (typed twice, with the warning), not typed to unlock.</summary>
    public bool IsNew => Mode != PassphraseMode.Existing;

    /// <summary>"I've forgotten it" is offered where an existing passphrase is asked for.</summary>
    public bool CanForget => Mode == PassphraseMode.Existing;

    public string Title => Mode switch
    {
        PassphraseMode.Existing => Loc.T("Type your passphrase"),
        PassphraseMode.Change => Loc.T("Change the passphrase"),
        PassphraseMode.StartOver => Loc.T("Set a new passphrase"),
        _ => Loc.T("Choose a passphrase"),
    };

    public string Explanation => Mode switch
    {
        PassphraseMode.Existing => Loc.T("Your cloud folder already has Saldo's backups, locked with a passphrase set before, on this device or another. Type it to use them here. Saldo asks for it only once on each device."),
        PassphraseMode.Change => Loc.T("Your backups in the cloud are locked again with the new passphrase, and the old one stops working. Your other devices will ask for the new one."),
        PassphraseMode.StartOver => Loc.T("Without the old passphrase, the backups already in the cloud can't be read by anyone, Saldo included. They stay there and are cleared away over time. New backups are locked with the new passphrase."),
        _ => Loc.T("Your backups are locked on this device before they leave it, with a key made from this passphrase. Without it nobody can read them, not even whoever runs your cloud."),
    };

    /// <summary>Said every time a passphrase is chosen, in words that can't be missed.</summary>
    public string Warning => Loc.T("If you lose this passphrase, nobody can read your backups in the cloud: not you, and not Saldo. Your data on this device and its own backups are not affected. Keep it somewhere safe, such as a password manager.");

    public string ConfirmText => Mode switch
    {
        PassphraseMode.Existing => Loc.T("Unlock"),
        PassphraseMode.Change => Loc.T("Change passphrase"),
        _ => Loc.T("Set passphrase"),
    };

    /// <summary>What is wrong with what is typed so far, before anything is tried; null when it can be tried.</summary>
    public string? Problem
    {
        get
        {
            if (!IsNew)
            {
                return string.IsNullOrEmpty(Passphrase) ? Loc.T("Type a passphrase.") : null;
            }

            if (CloudKey.FindProblem(Passphrase) is { } problem)
            {
                return Loc.T(problem);
            }

            return Repeat != Passphrase ? Loc.T("The two passphrases are not the same.") : null;
        }
    }

    /// <summary>The problem is said once something is typed, not before.</summary>
    public bool ShowsProblem => Problem is not null && Passphrase.Length > 0;

    private bool CanConfirm() => !IsBusy && Problem is null && (!IsNew || Understood);

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private async Task ConfirmAsync()
    {
        ErrorMessage = null;
        IsBusy = true;
        BusyText = Loc.T("Making the key from your passphrase. This takes a moment on purpose…");
        try
        {
            switch (Mode)
            {
                case PassphraseMode.New:
                    await _cloud.SetPassphraseAsync(Passphrase);
                    break;
                case PassphraseMode.Existing:
                    await _cloud.UnlockAsync(Passphrase);
                    break;
                case PassphraseMode.Change:
                    var progress = new Progress<(int Done, int Total)>(p =>
                        BusyText = p.Total == 0 ? BusyText : Loc.F("Locking backup {0} of {1} again…", Math.Min(p.Done + 1, p.Total), p.Total));
                    await _cloud.ChangePassphraseAsync(Passphrase, progress);
                    break;
                case PassphraseMode.StartOver:
                    await _cloud.StartOverAsync(Passphrase);
                    break;
            }

            RequestClose?.Invoke(this, true);
        }
        catch (WrongPassphraseException)
        {
            ErrorMessage = Loc.T("That isn't the passphrase your backups were made with. Check for typing errors, or choose \"I've forgotten it\".");
        }
        catch (CloudStorageException ex)
        {
            ErrorMessage = CloudWords.Describe(ex.Problem);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
        finally
        {
            IsBusy = false;
            BusyText = null;
        }
    }

    /// <summary>"I've forgotten it": on to choosing a new one, with what that costs said first.</summary>
    [RelayCommand(CanExecute = nameof(CanForgetNow))]
    private void Forgot()
    {
        ErrorMessage = null;
        Passphrase = Repeat = string.Empty;
        Understood = false;
        Mode = PassphraseMode.StartOver;
    }

    private bool CanForgetNow() => !IsBusy;

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(this, false);

    partial void OnPassphraseChanged(string value) => ProblemChanged();

    partial void OnRepeatChanged(string value) => ProblemChanged();

    partial void OnModeChanged(PassphraseMode value) => ProblemChanged();

    private void ProblemChanged()
    {
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(ShowsProblem));
    }
}

/// <summary>The cloud's problems in the user's words.</summary>
public static class CloudWords
{
    public static string Describe(CloudProblem problem) => problem switch
    {
        CloudProblem.Offline => Loc.T("Saldo can't reach the cloud just now. Check the connection and try again."),
        CloudProblem.NotSignedIn => Loc.T("Saldo is no longer signed in. Sign in again under Settings."),
        CloudProblem.Full => Loc.T("Your cloud storage is full."),
        CloudProblem.NotFound => Loc.T("That file is no longer in your cloud folder."),
        CloudProblem.Untrusted => Loc.T("Saldo didn't connect: the server's certificate isn't the one you trusted. If you renewed it, connect again under Settings."),
        _ => Loc.T("The cloud turned the request down. The details are in the log."),
    };

    /// <summary>What the browser shows when Google sends it back to Saldo after signing in.</summary>
    public static string SignInPage(bool done) => done
        ? Loc.T("Saldo is signed in to Google Drive. You can close this tab and go back to Saldo.")
        : Loc.T("Saldo was not signed in. You can close this tab and try again in Saldo.");
}
