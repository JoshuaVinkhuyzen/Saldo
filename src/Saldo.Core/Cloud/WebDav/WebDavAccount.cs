using System.Net;
using System.Net.Sockets;

namespace Saldo.Core.Cloud.WebDav;

/// <summary>What the user types to reach their own server.</summary>
/// <param name="TrustedCertificate">The SHA-256 fingerprint of a certificate the user looked at and chose to trust; null for none.</param>
public sealed record ServerLogin(string Address, string UserName, string Password, string? TrustedCertificate = null);

/// <summary>
/// The user's own server, once Saldo has found its WebDAV folder: what the device keeps to reach it
/// again. The password is in it, so it lives only in the <see cref="SecretStore"/>.
/// </summary>
public sealed class WebDavAccount
{
    /// <summary>The folder Saldo's own "Saldo" folder goes in; always ends in a slash.</summary>
    public required string Address { get; init; }

    public required string UserName { get; init; }

    public required string Password { get; init; }

    /// <summary>The one certificate accepted although the device doesn't trust it: a home server's own.</summary>
    public string? TrustedCertificate { get; init; }

    /// <summary>
    /// The account as the user knows it, and what tells one account from another: "joshua @ nas.local:5006/home".
    /// Nextcloud's long path is left out; it says nothing and has two spellings.
    /// </summary>
    public string DisplayName()
    {
        var uri = new Uri(Address);
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        var nextcloud = path.IndexOf("/remote.php", StringComparison.OrdinalIgnoreCase);
        path = (nextcloud >= 0 ? path[..nextcloud] : path).TrimEnd('/');
        return $"{UserName} @ {uri.Authority}{path}";
    }
}

/// <summary>What typed text means as a server's address.</summary>
public static class ServerAddress
{
    // Where a Nextcloud or ownCloud address stops being the server and starts being a page of it:
    // people copy what the browser shows.
    private static readonly string[] CloudPages = ["/index.php", "/remote.php", "/apps/", "/login", "/settings/"];

    /// <summary>The address as a folder (https unless http is typed), or null when it isn't one.</summary>
    public static Uri? Parse(string typed)
    {
        var text = typed.Trim();
        foreach (var (written, meant) in new[] { ("davs://", "https://"), ("dav://", "http://"), ("webdavs://", "https://"), ("webdav://", "http://") })
        {
            if (text.StartsWith(written, StringComparison.OrdinalIgnoreCase))
            {
                text = meant + text[written.Length..];
                break;
            }
        }

        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "https://" + text;
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || uri.Host.Length == 0)
        {
            return null;
        }

        // A user name in the address, a query and a fragment are not part of the folder.
        return new UriBuilder(uri.Scheme, uri.Host, uri.IsDefaultPort ? -1 : uri.Port, uri.AbsolutePath.TrimEnd('/') + "/").Uri;
    }

    /// <summary>
    /// Where the WebDAV folder may be, the likeliest first: the address itself, then where Nextcloud
    /// and ownCloud keep it, so that the address in the browser's bar is enough.
    /// </summary>
    public static IReadOnlyList<Uri> Candidates(Uri address, string userName)
    {
        var path = address.AbsolutePath;
        var cut = CloudPages.Select(p => path.IndexOf(p, StringComparison.OrdinalIgnoreCase)).Where(i => i >= 0).DefaultIfEmpty(path.Length - 1).Min();
        var server = new Uri(address, path[..cut] + "/");
        return new[]
            {
                address,
                new Uri(server, $"remote.php/dav/files/{Uri.EscapeDataString(userName)}/"),
                new Uri(server, "remote.php/webdav/"),
            }
            .Distinct()
            .ToList();
    }

    /// <summary>
    /// Whether the address can only be on the user's own network (or a VPN into it). Only there may
    /// a password go without https.
    /// </summary>
    public static bool IsAtHome(Uri address)
    {
        if (IPAddress.TryParse(address.Host.Trim('[', ']'), out var ip))
        {
            ip = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
            if (IPAddress.IsLoopback(ip))
            {
                return true;
            }

            var bytes = ip.GetAddressBytes();
            return ip.AddressFamily == AddressFamily.InterNetwork
                ? bytes[0] == 10
                    || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                    || (bytes[0] == 192 && bytes[1] == 168)
                    || (bytes[0] == 169 && bytes[1] == 254)
                    || (bytes[0] == 100 && bytes[1] is >= 64 and <= 127) // Tailscale and the like
                : ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal;
        }

        var host = address.Host.TrimEnd('.');
        return !host.Contains('.')
            || new[] { ".local", ".lan", ".home", ".internal", ".home.arpa", ".fritz.box", ".localhost" }.Any(end => host.EndsWith(end, StringComparison.OrdinalIgnoreCase));
    }
}
