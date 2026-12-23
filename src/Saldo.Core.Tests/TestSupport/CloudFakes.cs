using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Saldo.Core.Cloud;
using Saldo.Core.Diagnostics;

namespace Saldo.Core.Tests.TestSupport;

/// <summary>Stands in for DPAPI or the Keystore: marks what it protected, and refuses anything it didn't.</summary>
public sealed class TestProtector : ISecretProtector
{
    private static readonly byte[] Mark = "protected:"u8.ToArray();

    public byte[] Protect(byte[] secret) => [.. Mark, .. secret.Select(b => (byte)(b ^ 0x5A))];

    public byte[] Unprotect(byte[] protectedSecret)
    {
        if (!protectedSecret.AsSpan().StartsWith(Mark))
        {
            throw new InvalidOperationException("Not protected here.");
        }

        return protectedSecret[Mark.Length..].Select(b => (byte)(b ^ 0x5A)).ToArray();
    }
}

/// <summary>A log a test can read back.</summary>
public sealed class ListLog : ILog
{
    public ConcurrentQueue<string> Lines { get; } = new();

    public string FilePath => "test.log";

    public void Info(string message) => Lines.Enqueue("INFO " + message);

    public void Error(string message, Exception? exception = null) => Lines.Enqueue("ERROR " + message + (exception is null ? string.Empty : " " + exception));

    public string All => string.Join('\n', Lines);
}

/// <summary>A storage that does what the one inside does, until a test makes it fail.</summary>
public sealed class FlakyStorage(ICloudStorage inner) : ICloudStorage
{
    /// <summary>When set, every call fails with this problem.</summary>
    public CloudProblem? FailEverything { get; set; }

    /// <summary>When set, writes fail with this problem, after reading half of what is sent.</summary>
    public CloudProblem? FailWrites { get; set; }

    public int Writes { get; private set; }

    public Task<IReadOnlyList<CloudFile>> ListAsync(CancellationToken ct = default)
    {
        Fail();
        return inner.ListAsync(ct);
    }

    public Task ReadAsync(string name, Stream destination, CancellationToken ct = default)
    {
        Fail();
        return inner.ReadAsync(name, destination, ct);
    }

    public async Task WriteAsync(string name, Stream content, CancellationToken ct = default)
    {
        Fail();
        if (FailWrites is { } problem)
        {
            var half = new byte[Math.Max(1, content.Length / 2)];
            _ = await content.ReadAsync(half, ct);
            throw new CloudStorageException(problem, "Made to fail by the test.");
        }

        Writes++;
        await inner.WriteAsync(name, content, ct);
    }

    public Task DeleteAsync(string name, CancellationToken ct = default)
    {
        Fail();
        return inner.DeleteAsync(name, ct);
    }

    private void Fail()
    {
        if (FailEverything is { } problem)
        {
            throw new CloudStorageException(problem, "Made to fail by the test.");
        }
    }
}

/// <summary>A connector over any storage, signed in from the start, with a name for the account.</summary>
public sealed class TestConnector(ICloudStorage storage, string account = "test@example.com") : ICloudConnector
{
    public string Id => "Test";

    public bool IsAvailable => true;

    public bool IsSignedIn { get; set; } = true;

    public ICloudStorage Storage => storage;

    public int SignOuts { get; private set; }

    public Task<string> SignInAsync(CancellationToken ct = default)
    {
        IsSignedIn = true;
        return Task.FromResult(account);
    }

    public Task SignOutAsync(CancellationToken ct = default)
    {
        SignOuts++;
        IsSignedIn = false;
        return Task.CompletedTask;
    }
}

/// <summary>An HTTP handler a test writes the answers of, recording what was asked.</summary>
public sealed class FakeHttp(Func<HttpRequestMessage, string?, HttpResponseMessage> answer) : HttpMessageHandler
{
    public List<(HttpMethod Method, Uri Uri, string? Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (Requests)
        {
            Requests.Add((request.Method, request.RequestUri!, body));
        }

        return answer(request, body);
    }

    public static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

/// <summary>
/// Enough of Google Drive's REST API for <see cref="Cloud.Google.GoogleDriveStorage"/>: folders,
/// listing by parent, resumable uploads, downloads, the bin, and "about". It checks the token on
/// every call, and can be told to refuse the next one (as an expired token is).
/// </summary>
public sealed class FakeDrive : HttpMessageHandler
{
    private readonly Dictionary<string, (string Name, string? Parent, bool Folder, byte[] Content, bool Trashed, DateTime Modified)> _files = [];
    private readonly Dictionary<string, (string? Id, string? Name, string? Parent)> _sessions = [];
    private int _next;

    public string ValidToken { get; set; } = "token-1";

    public int Calls { get; private set; }

    public IEnumerable<string> TrashedNames => _files.Values.Where(f => f.Trashed).Select(f => f.Name);

    public int FoldersNamedSaldo => _files.Values.Count(f => f.Folder && f.Name == "Saldo" && !f.Trashed);

    /// <summary>When set, every call fails with this status.</summary>
    public HttpStatusCode? FailWith { get; set; }

    /// <summary>When set, every call fails as an unreachable server does.</summary>
    public bool Unreachable { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        if (Unreachable)
        {
            throw new HttpRequestException("No route to host (fake).");
        }

        if (FailWith is { } status)
        {
            return FakeHttp.Json(status, status == HttpStatusCode.Forbidden
                ? """{"error":{"code":403,"errors":[{"reason":"storageQuotaExceeded"}]}}"""
                : """{"error":{"code":500,"errors":[{"reason":"backendError"}]}}""");
        }

        if (request.Headers.Authorization?.Parameter != ValidToken)
        {
            return FakeHttp.Json(HttpStatusCode.Unauthorized, """{"error":{"code":401,"errors":[{"reason":"authError"}]}}""");
        }

        var uri = request.RequestUri!;
        var path = uri.AbsolutePath;
        var query = Cloud.Google.GoogleLoopbackAuthorizer.ParseQuery(uri.Query.TrimStart('?'));
        var body = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(cancellationToken);

        lock (_files)
        {
            if (path == "/drive/v3/about")
            {
                return FakeHttp.Json(HttpStatusCode.OK, """{"user":{"displayName":"Test","emailAddress":"someone@example.com"}}""");
            }

            if (path == "/drive/v3/files" && request.Method == HttpMethod.Get)
            {
                return FakeHttp.Json(HttpStatusCode.OK, List(query["q"]));
            }

            if (path == "/drive/v3/files" && request.Method == HttpMethod.Post)
            {
                var meta = JsonDocument.Parse(body!).RootElement;
                var id = NewId();
                _files[id] = (meta.GetProperty("name").GetString()!, Parent(meta), true, [], false, DateTime.UtcNow);
                return FakeHttp.Json(HttpStatusCode.OK, $$"""{"id":"{{id}}"}""");
            }

            if (path.StartsWith("/drive/v3/files/", StringComparison.Ordinal) && request.Method == HttpMethod.Get && query.GetValueOrDefault("alt") == "media")
            {
                var id = path["/drive/v3/files/".Length..];
                return _files.TryGetValue(id, out var file) && !file.Trashed
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file.Content) }
                    : FakeHttp.Json(HttpStatusCode.NotFound, """{"error":{"code":404,"errors":[{"reason":"notFound"}]}}""");
            }

            if (path.StartsWith("/drive/v3/files/", StringComparison.Ordinal) && request.Method == HttpMethod.Patch)
            {
                var id = path["/drive/v3/files/".Length..];
                var file = _files[id];
                if (JsonDocument.Parse(body!).RootElement.TryGetProperty("trashed", out var trashed) && trashed.GetBoolean())
                {
                    _files[id] = file with { Trashed = true };
                }

                return FakeHttp.Json(HttpStatusCode.OK, $$"""{"id":"{{id}}"}""");
            }

            if (path.StartsWith("/upload/drive/v3/files", StringComparison.Ordinal) && query.GetValueOrDefault("uploadType") == "resumable")
            {
                var session = "s" + NewId();
                var existing = path.Length > "/upload/drive/v3/files/".Length ? path["/upload/drive/v3/files/".Length..] : null;
                var meta = JsonDocument.Parse(body!).RootElement;
                _sessions[session] = (existing, meta.TryGetProperty("name", out var n) ? n.GetString() : null, Parent(meta));
                var response = new HttpResponseMessage(HttpStatusCode.OK);
                response.Headers.Location = new Uri($"https://www.googleapis.com/upload/session/{session}");
                return response;
            }

            if (path.StartsWith("/upload/session/", StringComparison.Ordinal) && request.Method == HttpMethod.Put)
            {
                var session = _sessions[path["/upload/session/".Length..]];
                var id = session.Id ?? NewId();
                var old = _files.GetValueOrDefault(id);
                _files[id] = (session.Name ?? old.Name, session.Parent ?? old.Parent, false, body ?? [], false, DateTime.UtcNow.AddTicks(_next));
                return FakeHttp.Json(HttpStatusCode.OK, $$"""{"id":"{{id}}"}""");
            }
        }

        return FakeHttp.Json(HttpStatusCode.BadRequest, """{"error":{"code":400,"errors":[{"reason":"badRequest"}]}}""");
    }

    private string NewId() => "f" + Interlocked.Increment(ref _next);

    private static string? Parent(JsonElement meta) =>
        meta.TryGetProperty("parents", out var parents) && parents.GetArrayLength() > 0 ? parents[0].GetString() : null;

    /// <summary>The two queries Saldo asks: the Saldo folder at the top, and the files in a folder.</summary>
    private string List(string q)
    {
        IEnumerable<KeyValuePair<string, (string Name, string? Parent, bool Folder, byte[] Content, bool Trashed, DateTime Modified)>> found = _files.Where(f => !f.Value.Trashed);
        if (q.Contains("'root' in parents", StringComparison.Ordinal))
        {
            found = found.Where(f => f.Value.Folder && f.Value.Parent == "root" && q.Contains($"name = '{f.Value.Name}'", StringComparison.Ordinal));
        }
        else
        {
            var parent = q[1..q.IndexOf('\'', 1)];
            found = found.Where(f => f.Value.Parent == parent && !f.Value.Folder);
        }

        var files = found.Select(f => $$"""{"id":"{{f.Key}}","name":"{{f.Value.Name}}","size":"{{f.Value.Content.Length}}","modifiedTime":"{{f.Value.Modified:O}}"}""");
        return $$"""{"files":[{{string.Join(',', files)}}]}""";
    }
}

/// <summary>Google's sign-in as the Drive tests need it: a token, renewed when asked.</summary>
public sealed class FakeAuthorizer(FakeDrive drive) : Cloud.Google.IGoogleAuthorizer
{
    public bool IsAvailable => true;

    public bool HasSignIn { get; set; } = true;

    public int Renewals { get; private set; }

    public string Current { get; set; } = "token-1";

    public Task SignInAsync(CancellationToken ct = default)
    {
        HasSignIn = true;
        return Task.CompletedTask;
    }

    public Task<string> GetAccessTokenAsync(bool renew, CancellationToken ct = default)
    {
        if (!HasSignIn)
        {
            throw new CloudStorageException(CloudProblem.NotSignedIn, "Not signed in (fake).");
        }

        if (renew)
        {
            Renewals++;
            Current = drive.ValidToken;
        }

        return Task.FromResult(Current);
    }

    public Task SignOutAsync(CancellationToken ct = default)
    {
        HasSignIn = false;
        return Task.CompletedTask;
    }
}
