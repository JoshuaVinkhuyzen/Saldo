using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Saldo.Core.Cloud.WebDav;

/// <summary>
/// Saldo's folder on the user's own server, over WebDAV (RFC 4918): Nextcloud, ownCloud, and most
/// home NAS boxes speak it. A visible "Saldo" folder is made in the folder the user connected.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><see cref="WriteAsync"/> uploads beside the file and then moves it into place, so a write
/// cut short leaves the old file as it was, on servers that write in place too.</item>
/// <item>An answer that isn't WebDAV's (a hotel's sign-in page, another device with the same address
/// on another network) counts as no connection: Saldo tries again later.</item>
/// </list>
/// </remarks>
public sealed class WebDavStorage : ICloudStorage
{
    public const string FolderName = "Saldo";
    private const string Partial = ".partial";
    private static readonly HttpMethod PropFind = new("PROPFIND");
    private static readonly HttpMethod MkCol = new("MKCOL");
    private static readonly HttpMethod Move = new("MOVE");
    private static readonly XNamespace Dav = "DAV:";

    private readonly WebDavConnection _connection;
    private readonly Uri _root;
    private readonly Uri _folder;

    internal WebDavStorage(WebDavConnection connection, Uri root)
    {
        _connection = connection;
        _root = root;
        _folder = new Uri(root, FolderName + "/");
    }

    /// <summary>What answers a question about a folder.</summary>
    internal enum FolderAnswer
    {
        /// <summary>It is a WebDAV folder.</summary>
        Found,

        /// <summary>The server is there, but no WebDAV folder is.</summary>
        NotWebDav,

        /// <summary>The user name or password is turned down.</summary>
        WrongLogin,
    }

    public async Task<IReadOnlyList<CloudFile>> ListAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        var files = await ListAllAsync(ct);
        foreach (var stale in files.Where(f => f.Name.EndsWith(Partial, StringComparison.Ordinal)
            && f.ModifiedUtc > DateTime.MinValue && f.ModifiedUtc < DateTime.UtcNow.AddDays(-1)))
        {
            // Left by an upload whose connection broke. A day old: not one another device is making.
            await TryDeleteAsync(stale.Name, ct);
        }

        return files
            .Where(f => CloudNames.IsValid(f.Name) && !f.Name.EndsWith(Partial, StringComparison.Ordinal))
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .ToList();
    }

    public async Task ReadAsync(string name, Stream destination, CancellationToken ct = default)
    {
        CloudNames.Check(name);
        await Background.Hop();
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, UriOf(name)), ct, HttpCompletionOption.ResponseHeadersRead);
        ThrowUnlessDone(response);
        try
        {
            await response.Content.CopyToAsync(destination, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new CloudStorageException(CloudProblem.Offline, "The download from the server was cut off.", ex);
        }
    }

    public async Task WriteAsync(string name, Stream content, CancellationToken ct = default)
    {
        CloudNames.Check(name);
        await Background.Hop();

        // Its length has to be known (many servers refuse a chunked upload), and it may be sent twice.
        MemoryStream? buffer = null;
        if (!content.CanSeek)
        {
            buffer = new MemoryStream();
            await content.CopyToAsync(buffer, ct);
            buffer.Position = 0;
            content = buffer;
        }

        var partial = name + Partial;
        try
        {
            var start = content.Position;
            var status = await PutAsync(partial, content, start, ct);
            if (status is HttpStatusCode.NotFound or HttpStatusCode.Conflict)
            {
                // The Saldo folder isn't there yet.
                await MakeFolderAsync(ct);
                status = await PutAsync(partial, content, start, ct);
            }

            ThrowUnlessDone(status);
            await MoveIntoPlaceAsync(partial, name, ct);
        }
        catch (Exception)
        {
            await TryDeleteAsync(partial, CancellationToken.None);
            throw;
        }
        finally
        {
            if (buffer is not null)
            {
                await buffer.DisposeAsync();
            }
        }
    }

    public async Task DeleteAsync(string name, CancellationToken ct = default)
    {
        CloudNames.Check(name);
        await Background.Hop();
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Delete, UriOf(name)), ct);
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            ThrowUnlessDone(response);
        }
    }

    /// <summary>Asks whether the folder the user connected is a WebDAV folder, for signing in. A redirect is handed back in <c>Moved</c>.</summary>
    internal async Task<(FolderAnswer Answer, Uri? Moved)> AskAsync(CancellationToken ct)
    {
        using var response = await SendAsync(() => PropFindRequest(_root, "0"), ct);
        if (response.StatusCode == HttpStatusCode.MultiStatus)
        {
            return (await ReadListingAsync(response, ct) is null ? FolderAnswer.NotWebDav : FolderAnswer.Found, null);
        }

        if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
        {
            return (FolderAnswer.NotWebDav, new Uri(_root, location));
        }

        if ((int)response.StatusCode is 429 or >= 502 and <= 504)
        {
            ThrowUnlessDone(response);
        }

        return (response.StatusCode == HttpStatusCode.Unauthorized ? FolderAnswer.WrongLogin : FolderAnswer.NotWebDav, null);
    }

    private Uri UriOf(string name) => new(_folder, Uri.EscapeDataString(name));

    /// <summary>Every file in the Saldo folder, unfinished uploads too; the folder is made when it isn't there.</summary>
    private async Task<List<CloudFile>> ListAllAsync(CancellationToken ct)
    {
        using var response = await SendAsync(() => PropFindRequest(_folder, "1"), ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            await MakeFolderAsync(ct);
            return [];
        }

        ThrowUnlessDone(response);
        return response.StatusCode == HttpStatusCode.MultiStatus && await ReadListingAsync(response, ct) is { } files
            ? files
            : throw new CloudStorageException(CloudProblem.Offline, "What answered at the server's address was not WebDAV.");
    }

    private async Task MakeFolderAsync(CancellationToken ct)
    {
        using var response = await SendAsync(() => new HttpRequestMessage(MkCol, _folder), ct);

        // 405: it is there already, made by another device just now.
        if (response.StatusCode != HttpStatusCode.MethodNotAllowed)
        {
            ThrowUnlessDone(response);
        }
    }

    private async Task<HttpStatusCode> PutAsync(string name, Stream content, long start, CancellationToken ct)
    {
        using var response = await SendAsync(
            () =>
            {
                content.Position = start;
                var request = new HttpRequestMessage(HttpMethod.Put, UriOf(name)) { Content = new StreamContent(new NonClosingStream(content)) };
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                request.Content.Headers.ContentLength = content.Length - start;
                return request;
            },
            ct);
        return StatusOf(response);
    }

    private async Task MoveIntoPlaceAsync(string from, string to, CancellationToken ct)
    {
        var target = UriOf(to);
        var status = await MoveAsync(from, target.AbsoluteUri, ct);

        // Behind a proxy that handles https, a server may not know itself by the address Saldo uses,
        // and takes it for another server's. Then the path alone, or the address as the server
        // itself sees it: with http. (Only a name in a header: nothing is sent over http.)
        foreach (var other in new[] { target.AbsolutePath, "http://" + target.Authority + target.AbsolutePath })
        {
            if (status is not (HttpStatusCode.BadGateway or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.Conflict))
            {
                break;
            }

            status = await MoveAsync(from, other, ct);
        }

        ThrowUnlessDone(status);
    }

    private async Task<HttpStatusCode> MoveAsync(string from, string destination, CancellationToken ct)
    {
        using var response = await SendAsync(
            () =>
            {
                var request = new HttpRequestMessage(Move, UriOf(from));
                request.Headers.TryAddWithoutValidation("Destination", destination);
                request.Headers.TryAddWithoutValidation("Overwrite", "T");
                return request;
            },
            ct);
        return StatusOf(response);
    }

    private async Task TryDeleteAsync(string name, CancellationToken ct)
    {
        try
        {
            using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Delete, UriOf(name)), ct);
        }
        catch (CloudStorageException)
        {
            // Left for a later listing to clear away.
        }
    }

    private static HttpRequestMessage PropFindRequest(Uri uri, string depth)
    {
        var request = new HttpRequestMessage(PropFind, uri)
        {
            Content = new StringContent(
                """<?xml version="1.0" encoding="utf-8"?><d:propfind xmlns:d="DAV:"><d:prop><d:resourcetype/><d:getcontentlength/><d:getlastmodified/></d:prop></d:propfind>""",
                Encoding.UTF8,
                "application/xml"),
        };
        request.Headers.TryAddWithoutValidation("Depth", depth);
        return request;
    }

    /// <summary>The files in a multistatus answer; null when it isn't one.</summary>
    private static async Task<List<CloudFile>?> ReadListingAsync(HttpResponseMessage response, CancellationToken ct)
    {
        XDocument document;
        try
        {
            await using var body = await response.Content.ReadAsStreamAsync(ct);
            using var reader = XmlReader.Create(body, new XmlReaderSettings { Async = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            document = await XDocument.LoadAsync(reader, LoadOptions.None, ct);
        }
        catch (XmlException)
        {
            return null;
        }

        if (document.Root?.Name != Dav + "multistatus")
        {
            return null;
        }

        var files = new List<CloudFile>();
        foreach (var item in document.Root.Elements(Dav + "response"))
        {
            // Properties come in groups by status; one the server doesn't have is in a 404 group, empty.
            var properties = item.Elements(Dav + "propstat").Elements(Dav + "prop").ToList();
            var href = item.Element(Dav + "href")?.Value.Trim();
            if (string.IsNullOrEmpty(href) || href.EndsWith('/') || properties.Elements(Dav + "resourcetype").Elements(Dav + "collection").Any())
            {
                continue;
            }

            _ = long.TryParse(Value("getcontentlength"), NumberStyles.None, CultureInfo.InvariantCulture, out var size);
            var modified = DateTime.TryParse(Value("getlastmodified"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc)
                ? utc
                : DateTime.MinValue;
            files.Add(new CloudFile(Uri.UnescapeDataString(href[(href.LastIndexOf('/') + 1)..]), size, modified));

            string? Value(string name) => properties.Elements(Dav + name).Select(e => e.Value.Trim()).FirstOrDefault(v => v.Length > 0);
        }

        return files;
    }

    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> make, CancellationToken ct, HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        using var request = make();
        try
        {
            return await _connection.Client.SendAsync(request, completion, ct);
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.SecureConnectionError && _connection.RejectedCertificate is not null)
        {
            throw new CloudStorageException(CloudProblem.Untrusted, "The server's certificate is not one this device trusts, nor the one the user trusted.", ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new CloudStorageException(CloudProblem.Offline, "The server could not be reached.", ex);
        }
    }

    /// <summary>A plain "OK" with a web page is a network's sign-in page: it says so to anything, an upload too.</summary>
    private static HttpStatusCode StatusOf(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.OK && response.Content.Headers.ContentType?.MediaType == "text/html"
            ? HttpStatusCode.Redirect
            : response.StatusCode;

    private static void ThrowUnlessDone(HttpResponseMessage response) => ThrowUnlessDone(StatusOf(response));

    private static void ThrowUnlessDone(HttpStatusCode status)
    {
        var code = (int)status;
        if (code is >= 200 and < 300)
        {
            return;
        }

        throw new CloudStorageException(
            code switch
            {
                401 => CloudProblem.NotSignedIn,
                404 => CloudProblem.NotFound,
                507 => CloudProblem.Full,

                // Sent elsewhere (a hotel's sign-in page), busy, locked or down: later.
                >= 300 and < 400 or 408 or 423 or 429 or >= 500 => CloudProblem.Offline,
                _ => CloudProblem.Refused,
            },
            $"The server answered {code}.");
    }
}
