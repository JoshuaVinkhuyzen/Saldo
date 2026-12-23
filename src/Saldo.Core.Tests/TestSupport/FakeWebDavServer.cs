using System.Net;
using System.Text;
using System.Xml.Linq;

namespace Saldo.Core.Tests.TestSupport;

/// <summary>
/// A small WebDAV server on this computer, in memory: real HTTP, so the real connection is tested,
/// password and all. It can be told to act like the servers and networks people really have.
/// </summary>
public sealed class FakeWebDavServer : IDisposable
{
    public const string UserName = "anna";
    public const string Password = "geheim ü";

    private readonly HttpListener _listener;
    private readonly Dictionary<string, (byte[] Content, DateTime Modified)> _files = new(StringComparer.Ordinal);
    private readonly HashSet<string> _folders = new(StringComparer.Ordinal);

    /// <param name="davPath">Where its WebDAV folder is: "/dav/", or Nextcloud's.</param>
    public FakeWebDavServer(string davPath = "/dav/")
    {
        DavPath = davPath;
        _folders.Add(davPath);
        for (var attempt = 0; ; attempt++)
        {
            Port = Random.Shared.Next(20_000, 60_000);
            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://localhost:{Port}/");
            try
            {
                _listener.Start();
                break;
            }
            catch (HttpListenerException) when (attempt < 20)
            {
                // The port is taken: another.
            }
        }

        _ = Task.Run(ListenAsync);
    }

    public string DavPath { get; }

    public int Port { get; }

    public string Root => $"http://localhost:{Port}";

    public string Address => Root + DavPath;

    /// <summary>The password it accepts; change it as the user would on the server.</summary>
    public string Accepts { get; set; } = Password;

    /// <summary>When set, answers every request with a password that way instead.</summary>
    public Func<string, HttpStatusCode?>? FailWith { get; set; }

    /// <summary>A hotel's network: every address gives a sign-in page.</summary>
    public bool IsCaptivePortal { get; set; }

    /// <summary>Turns down a MOVE whose destination is a full address, as behind a proxy.</summary>
    public bool RefusesFullDestination { get; set; }

    public IReadOnlyCollection<string> Paths
    {
        get
        {
            lock (_files)
            {
                return [.. _files.Keys.Order(StringComparer.Ordinal)];
            }
        }
    }

    public void Put(string path, byte[] content, DateTime modifiedUtc)
    {
        lock (_files)
        {
            _files[path] = (content, modifiedUtc);
        }
    }

    public void Dispose() => _listener.Close();

    private async Task ListenAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            _ = Task.Run(() => AnswerAsync(context));
        }
    }

    private async Task AnswerAsync(HttpListenerContext context)
    {
        var response = context.Response;
        try
        {
            using var body = new MemoryStream();
            await context.Request.InputStream.CopyToAsync(body);
            var (status, content) = Answer(context, body.ToArray());
            response.StatusCode = (int)status;
            response.ContentLength64 = content.Length;
            await response.OutputStream.WriteAsync(content);

            // Close, not Dispose: Dispose cuts the connection, sometimes before the answer is out.
            response.Close();
        }
        catch (Exception ex) when (ex is HttpListenerException or IOException or ObjectDisposedException)
        {
            // The test is over, or the caller left.
        }
    }

    private (HttpStatusCode Status, byte[] Content) Answer(HttpListenerContext context, byte[] body)
    {
        var request = context.Request;
        if (IsCaptivePortal)
        {
            context.Response.ContentType = "text/html; charset=utf-8";
            return (HttpStatusCode.OK, "<html><body>Welcome to the hotel<br></body></html>"u8.ToArray());
        }

        var path = Uri.UnescapeDataString(request.Url!.AbsolutePath);
        if (!path.StartsWith(DavPath, StringComparison.Ordinal))
        {
            return (HttpStatusCode.MethodNotAllowed, []);
        }

        var expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{UserName}:{Accepts}"));
        if (request.Headers["Authorization"] != expected)
        {
            context.Response.AddHeader("WWW-Authenticate", "Basic realm=\"dav\"");
            return (HttpStatusCode.Unauthorized, []);
        }

        if (FailWith?.Invoke(request.HttpMethod) is { } failure)
        {
            return (failure, []);
        }

        lock (_files)
        {
            var parent = path[..(path.TrimEnd('/').LastIndexOf('/') + 1)];
            switch (request.HttpMethod)
            {
                case "PROPFIND":
                    return _folders.Contains(path) ? (HttpStatusCode.MultiStatus, List(path, request.Headers["Depth"] == "1")) : (HttpStatusCode.NotFound, []);
                case "MKCOL":
                    return _folders.Add(path) ? (HttpStatusCode.Created, []) : (HttpStatusCode.MethodNotAllowed, []);
                case "PUT":
                    if (!_folders.Contains(parent))
                    {
                        return (HttpStatusCode.Conflict, []);
                    }

                    _files[path] = (body, DateTime.UtcNow);
                    return (HttpStatusCode.Created, []);
                case "GET":
                    return _files.TryGetValue(path, out var file) ? (HttpStatusCode.OK, file.Content) : (HttpStatusCode.NotFound, []);
                case "DELETE":
                    return _files.Remove(path) ? (HttpStatusCode.NoContent, []) : (HttpStatusCode.NotFound, []);
                case "MOVE":
                    var destination = request.Headers["Destination"]!;
                    if (RefusesFullDestination && destination.Contains("://", StringComparison.Ordinal))
                    {
                        return (HttpStatusCode.BadGateway, []);
                    }

                    if (!_files.Remove(path, out var moved))
                    {
                        return (HttpStatusCode.NotFound, []);
                    }

                    _files[Uri.UnescapeDataString(new Uri(request.Url, destination).AbsolutePath)] = moved;
                    return (HttpStatusCode.Created, []);
                default:
                    return (HttpStatusCode.MethodNotAllowed, []);
            }
        }
    }

    private byte[] List(string folder, bool contents)
    {
        XNamespace d = "DAV:";
        XElement Item(string path, params object[] properties) => new(
            d + "response",
            new XElement(d + "href", string.Join('/', path.Split('/').Select(Uri.EscapeDataString))),
            new XElement(d + "propstat", new XElement(d + "prop", properties), new XElement(d + "status", "HTTP/1.1 200 OK")));

        var root = new XElement(d + "multistatus", new XAttribute(XNamespace.Xmlns + "d", d.NamespaceName), Item(folder, new XElement(d + "resourcetype", new XElement(d + "collection"))));
        if (contents)
        {
            root.Add(_files.Where(f => f.Key.StartsWith(folder, StringComparison.Ordinal)).Select(f => Item(
                f.Key,
                new XElement(d + "resourcetype"),
                new XElement(d + "getcontentlength", f.Value.Content.Length),
                new XElement(d + "getlastmodified", f.Value.Modified.ToString("R")))));
        }

        return Encoding.UTF8.GetBytes(root.ToString());
    }
}
