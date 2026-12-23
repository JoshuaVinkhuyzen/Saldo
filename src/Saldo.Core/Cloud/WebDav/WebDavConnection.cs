using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Saldo.Core.Cloud.WebDav;

/// <summary>
/// The connection to one server: its own <see cref="HttpClient"/>, since the password and the
/// certificate the user trusted belong to that server alone.
/// </summary>
/// <remarks>
/// <see cref="SocketsHttpHandler"/> on every platform: Android's own handler refuses WebDAV's
/// methods (PROPFIND, MKCOL, MOVE), and http, which a server at home may be all there is.
/// Redirects are never followed by themselves: the password would go along, or be dropped.
/// </remarks>
internal sealed class WebDavConnection : IDisposable
{
    private readonly string? _trusted;
    private volatile string? _rejected;

    public WebDavConnection(WebDavAccount account)
    {
        _trusted = account.TrustedCertificate;
        var server = new Uri(new Uri(account.Address), "/");
        var password = new NetworkCredential(account.UserName, account.Password);
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            PreAuthenticate = true,

            // Basic and Digest are what WebDAV servers ask for; never the Windows sign-in (NTLM).
            Credentials = new CredentialCache { { server, "Basic", password }, { server, "Digest", password } },
            ConnectTimeout = TimeSpan.FromSeconds(15),

            // A home connection's address changes now and then.
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        handler.SslOptions.RemoteCertificateValidationCallback = Accepts;
        Client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("Saldo");
    }

    public HttpClient Client { get; }

    /// <summary>The fingerprint of the certificate last turned down, for the user to look at.</summary>
    public string? RejectedCertificate => _rejected;

    public void Dispose() => Client.Dispose();

    private bool Accepts(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        if (errors == SslPolicyErrors.None)
        {
            return true;
        }

        if (certificate is null)
        {
            return false;
        }

        // Exactly the certificate the user trusted, and no other, however alike.
        var fingerprint = Fingerprint(certificate.GetRawCertData());
        if (fingerprint == _trusted)
        {
            return true;
        }

        _rejected = fingerprint;
        return false;
    }

    /// <summary>"AB:CD:…", as browsers and servers show a SHA-256 fingerprint.</summary>
    internal static string Fingerprint(byte[] certificate) =>
        string.Join(':', SHA256.HashData(certificate).Select(b => b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));
}
