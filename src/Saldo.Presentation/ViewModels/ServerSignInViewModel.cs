using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saldo.Core.Cloud;
using Saldo.Core.Cloud.WebDav;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// Connecting the user's own server (after 0.6.0): its address, a user name and a password. Saldo
/// finds the WebDAV folder itself, tries it out, and says plainly what stood in the way. A server
/// with a certificate of its own making, as at home, is trusted only after the user has seen its
/// fingerprint and said so.
/// </summary>
public partial class ServerSignInViewModel : ObservableObject, IClosableDialog
{
    private readonly CloudBackupService _cloud;
    private CancellationTokenSource? _connecting;

    public ServerSignInViewModel(CloudBackupService cloud)
    {
        _cloud = cloud;
        if (cloud.Server?.Account is { } known)
        {
            // Connecting again: only the password is typed once more.
            _address = known.Address;
            _userName = known.UserName;
            _trusted = known.TrustedCertificate;
        }
    }

    // The certificate trusted, once the user has said so (or did before).
    private string? _trusted;

    public event EventHandler<bool>? RequestClose;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnprotected))]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    private string _address = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    private string _userName = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    private string _password = string.Empty;

    [ObservableProperty]
    private string? _errorMessage;

    /// <summary>The fingerprint of a certificate this device doesn't trust, for the user to decide on; null when there is no such question.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AsksTrust))]
    [NotifyCanExecuteChangedFor(nameof(TrustCommand))]
    private string? _certificate;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand), nameof(TrustCommand))]
    private bool _isBusy;

    public bool AsksTrust => Certificate is not null;

    /// <summary>http was typed: what that means is said before anything is sent.</summary>
    public bool IsUnprotected => ServerAddress.Parse(Address) is { } address && address.Scheme == Uri.UriSchemeHttp;

    private bool CanConnect() => !IsBusy && !string.IsNullOrWhiteSpace(Address) && !string.IsNullOrWhiteSpace(UserName) && Password.Length > 0;

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private async Task ConnectAsync()
    {
        ErrorMessage = null;
        Certificate = null;
        IsBusy = true;
        using var connecting = new CancellationTokenSource();
        _connecting = connecting;
        try
        {
            await _cloud.ConnectServerAsync(new ServerLogin(Address, UserName, Password, _trusted), connecting.Token);
            RequestClose?.Invoke(this, true);
        }
        catch (OperationCanceledException)
        {
            // Cancelled: the dialog is closing.
        }
        catch (ServerSignInException ex) when (ex is { Problem: ServerProblem.Certificate, Certificate: { } certificate })
        {
            Certificate = certificate;
        }
        catch (ServerSignInException ex)
        {
            ErrorMessage = Describe(ex.Problem);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
        finally
        {
            _connecting = null;
            IsBusy = false;
        }
    }

    private bool CanTrust() => !IsBusy && AsksTrust;

    /// <summary>"Trust this server": exactly the certificate shown, from now on.</summary>
    [RelayCommand(CanExecute = nameof(CanTrust))]
    private Task TrustAsync()
    {
        _trusted = Certificate;
        return ConnectAsync();
    }

    [RelayCommand]
    private void Cancel()
    {
        _connecting?.Cancel();
        RequestClose?.Invoke(this, false);
    }

    // Another server's certificate is another question.
    partial void OnAddressChanged(string value)
    {
        _trusted = null;
        Certificate = null;
    }

    private static string Describe(ServerProblem problem) => problem switch
    {
        ServerProblem.Address => Loc.T("That isn't an address Saldo can use. It looks like https://cloud.example.com."),
        ServerProblem.NotSecure => Loc.T("Saldo only uses http on your own network, because your password would cross the internet unprotected. Use an address that starts with https://."),
        ServerProblem.WrongLogin => Loc.T("The server doesn't accept this user name and password. If you sign in with a code as well, make an app password on the server and use that."),
        ServerProblem.NotWebDav => Loc.T("The server answers, but Saldo found no WebDAV folder there. Turn on WebDAV on the server, and copy the WebDAV address it shows."),
        ServerProblem.CannotSave => Loc.T("Saldo can sign in, but can't save files in that folder. Check that this user may write there."),
        ServerProblem.Full => Loc.T("Your cloud storage is full."),
        _ => Loc.T("Nothing answers at that address. Check the address, and that the server is on. If it has no https, start the address with http://."),
    };
}
