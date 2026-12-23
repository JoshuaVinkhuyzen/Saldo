using System.Net;
using System.Text;
using Saldo.Core.Diagnostics;

namespace Saldo.Core.Tests.TestSupport;

/// <summary>
/// An <see cref="HttpMessageHandler"/> that answers from the test and never touches the network:
/// what a check for updates talks to in the tests. It remembers every request it was given.
/// </summary>
public sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _answer;

    public FakeHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) => _answer = answer;

    /// <summary>Answers every request with this status and body.</summary>
    public static FakeHttpHandler Replying(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new((_, _) => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") }));

    /// <summary>Answers every request with a GitHub release whose tag is <paramref name="tag"/>.</summary>
    public static FakeHttpHandler Release(string tag, string htmlUrl = "https://github.com/example/Saldo-releases/releases/tag/v9") =>
        Replying($$"""{"tag_name":"{{tag}}","html_url":"{{htmlUrl}}","draft":false,"prerelease":false}""");

    /// <summary>No connection at all: what a request sees when the computer is offline.</summary>
    public static FakeHttpHandler Offline() =>
        new((_, _) => throw new HttpRequestException("No such host is known."));

    /// <summary>Never answers, until the request is cancelled: a connection that hangs.</summary>
    public static FakeHttpHandler Hanging() =>
        new(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

    /// <summary>The requests made so far, in order.</summary>
    public List<HttpRequestMessage> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (Requests)
        {
            Requests.Add(request);
        }

        return _answer(request, cancellationToken);
    }
}

/// <summary>A log that keeps what was written, so a test can say a line was (or was not) left.</summary>
public sealed class UpdateLog : ILog
{
    public string FilePath => string.Empty;

    public List<string> Lines { get; } = [];

    public void Info(string message)
    {
        lock (Lines)
        {
            Lines.Add("info: " + message);
        }
    }

    public void Error(string message, Exception? exception = null)
    {
        lock (Lines)
        {
            Lines.Add("error: " + message);
        }
    }
}
