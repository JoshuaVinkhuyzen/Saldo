using Android.App;
using Android.Content;
using Android.Gms.Auth.Api.Identity;
using Android.Gms.Common;
using Android.Gms.Common.Apis;
using Android.Gms.Extensions;
using Saldo.Core.Cloud;
using Saldo.Core.Cloud.Google;
using Saldo.Core.Diagnostics;

namespace Saldo.Android;

/// <summary>
/// Signing in to Google on a phone: from the phone's own Google accounts, through Google Play
/// services' authorization client, the way Google asks Android apps to do it (0.5.0). The user
/// picks an account and allows Saldo its files in Drive; no browser, no password typed.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>No refresh token is kept</b>: Play services holds the permission, and hands Saldo a
/// fresh access token whenever asked, silently once allowed. What Saldo keeps is only a mark that
/// it was signed in (in the <see cref="SecretStore"/>).</item>
/// <item>Google recognises Saldo by its package name and signing key (an "Android" OAuth client in
/// Joshua's project; docs/google-drive-setup.md), so there is no client id to build in. A build
/// without the Windows client's id is treated as having no Google project at all.</item>
/// <item>Chosen over the browser with a loopback redirect: Google allows that only for desktop
/// clients, and on a phone the user would have to find their way back to Saldo by hand.</item>
/// </list>
/// </remarks>
internal sealed class PlayServicesAuthorizer(Context context, GoogleClient client, SecretStore secrets, ILog log) : IGoogleAuthorizer
{
    /// <summary>The request code the consent screen comes back to <see cref="MainActivity"/> with.</summary>
    public const int RequestCode = 0x5A1D;

    private static TaskCompletionSource<Intent?>? _consent;
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>This build knows Saldo's Google project, and the phone has Google Play services.</summary>
    public bool IsAvailable => client.IsConfigured && HasPlayServices();

    public bool HasSignIn => secrets.Read(SecretStore.SignInName) is { Length: > 0 };

    public async Task SignInAsync(CancellationToken ct = default)
    {
        await AuthorizeAsync(interactive: true, ct);
        secrets.Write(SecretStore.SignInName, "play-services"u8.ToArray());
        log.Info("Signed in to Google (Play services).");
    }

    public async Task<string> GetAccessTokenAsync(bool renew, CancellationToken ct = default)
    {
        if (!HasSignIn)
        {
            throw new CloudStorageException(CloudProblem.NotSignedIn, "There is no Google sign-in on this phone.");
        }

        // Play services keeps tokens fresh itself; asking again is the renewal.
        return await AuthorizeAsync(interactive: false, ct);
    }

    public Task SignOutAsync(CancellationToken ct = default)
    {
        // Forgotten here. Withdrawing Saldo's access at Google is the user's own step, under their
        // Google account's "Third-party apps and services"; Settings says the backups stay in Drive.
        secrets.Delete(SecretStore.SignInName);
        return Task.CompletedTask;
    }

    /// <summary>Asks Play services for Drive's permission; shows the consent screen only when interactive.</summary>
    private async Task<string> AuthorizeAsync(bool interactive, CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            var activity = MainActivity.Current ?? throw new CloudStorageException(CloudProblem.Refused, "Saldo's screen is not up.");
            var request = AuthorizationRequest.InvokeBuilder()
                .SetRequestedScopes([new Scope(GoogleClient.DriveFileScope)])
                .Build();

            AuthorizationResult result;
            try
            {
                result = await Identity.GetAuthorizationClient(activity).Authorize(request).AsAsync<AuthorizationResult>();
            }
            catch (ApiException ex)
            {
                throw Problem(ex);
            }

            if (result.HasResolution)
            {
                if (!interactive || result.PendingIntent is not { } consent)
                {
                    // The permission was withdrawn: only the user can give it again.
                    throw new CloudStorageException(CloudProblem.NotSignedIn, "Google needs the user to allow Saldo again.");
                }

                var answer = await AskAsync(activity, consent, ct);
                if (answer is null)
                {
                    throw new OperationCanceledException("The Google consent screen was closed.");
                }

                try
                {
                    result = Identity.GetAuthorizationClient(activity).GetAuthorizationResultFromIntent(answer);
                }
                catch (ApiException ex)
                {
                    throw Problem(ex);
                }
            }

            return result.AccessToken is { Length: > 0 } token
                ? token
                : throw new CloudStorageException(CloudProblem.Refused, "Google Play services gave no access token.");
        }
        finally
        {
            _one.Release();
        }
    }

    private static async Task<Intent?> AskAsync(Activity activity, PendingIntent consent, CancellationToken ct)
    {
        var answer = new TaskCompletionSource<Intent?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _consent = answer;
        using var cancel = ct.Register(() => answer.TrySetCanceled(ct));
        activity.RunOnUiThread(() => activity.StartIntentSenderForResult(consent.IntentSender, RequestCode, null, 0, 0, 0, null));
        return await answer.Task;
    }

    /// <summary>The consent screen came back (from <see cref="MainActivity.OnActivityResult"/>).</summary>
    public static void OnResult(Result result, Intent? data) =>
        _consent?.TrySetResult(result == Result.Ok ? data : null);

    private static CloudStorageException Problem(ApiException ex) => new(
        ex.StatusCode is CommonStatusCodes.NetworkError or CommonStatusCodes.Timeout ? CloudProblem.Offline : CloudProblem.Refused,
        $"Google Play services refused ({ex.StatusCode}).",
        ex);

    private bool HasPlayServices()
    {
        try
        {
            return GoogleApiAvailability.Instance.IsGooglePlayServicesAvailable(context) == ConnectionResult.Success;
        }
        catch (Exception ex)
        {
            log.Error("Google Play services could not be asked for.", ex);
            return false;
        }
    }
}
