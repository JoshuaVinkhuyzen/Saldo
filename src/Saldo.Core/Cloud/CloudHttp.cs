namespace Saldo.Core.Cloud;

/// <summary>
/// The one <see cref="HttpClient"/> the cloud code talks through: one for the app's life, as .NET
/// asks, with time enough for a large upload over a slow phone connection.
/// </summary>
public sealed class CloudHttp : IDisposable
{
    public HttpClient Client { get; } = new() { Timeout = TimeSpan.FromMinutes(10) };

    public CloudHttp() => Client.DefaultRequestHeaders.UserAgent.ParseAdd("Saldo");

    public void Dispose() => Client.Dispose();
}
