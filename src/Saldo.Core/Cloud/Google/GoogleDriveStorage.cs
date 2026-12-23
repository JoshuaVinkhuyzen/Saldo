using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Saldo.Core.Diagnostics;

namespace Saldo.Core.Cloud.Google;

/// <summary>
/// Saldo's folder in the user's Google Drive, over Drive's REST API (v3) with a plain
/// <see cref="HttpClient"/>. Not Google's .NET client library: it leans on Newtonsoft.Json and
/// reflection, which trimming and Android's full AOT handle badly, and it is several megabytes for
/// the five calls Saldo makes. With the <c>drive.file</c> scope Drive shows Saldo only the files it
/// made itself.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The folder is a visible one called "Saldo" at the top of My Drive, made on first use.</item>
/// <item>Uploads are resumable sessions sent in one go, so a file of any size goes the same way
/// (a plain multipart upload stops at 5 MB).</item>
/// <item><see cref="DeleteAsync"/> moves a file to Drive's bin, which empties itself after 30 days:
/// a backup pruned by mistake can still be fished out.</item>
/// </list>
/// </remarks>
public sealed class GoogleDriveStorage(IGoogleAuthorizer authorizer, HttpClient http, ILog log) : ICloudStorage
{
    public const string FolderName = "Saldo";
    private const string Api = "https://www.googleapis.com/drive/v3/";
    private const string Upload = "https://www.googleapis.com/upload/drive/v3/";
    private const string FolderType = "application/vnd.google-apps.folder";

    private string? _folderId;

    /// <summary>Forgets the folder found, as after signing in with another account.</summary>
    public void Forget() => _folderId = null;

    /// <summary>The signed-in account's e-mail address (or name), as the user knows it.</summary>
    public async Task<string> GetAccountAsync(CancellationToken ct = default)
    {
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, Api + "about?fields=user(displayName,emailAddress)"), ct);
        var about = await ReadAsync(response, CloudJson.Default.DriveAbout, ct);
        return about?.User?.EmailAddress ?? about?.User?.DisplayName ?? "Google";
    }

    public async Task<IReadOnlyList<CloudFile>> ListAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        return (await ListDriveFilesAsync(ct))
            .Where(f => f.Name is { } name && CloudNames.IsValid(name))
            .GroupBy(f => f.Name!, StringComparer.Ordinal)
            .Select(g => g.MaxBy(f => f.ModifiedTime)!)
            .Select(f => new CloudFile(f.Name!, f.Size ?? 0, f.ModifiedTime?.ToUniversalTime() ?? DateTime.MinValue))
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .ToList();
    }

    public async Task ReadAsync(string name, Stream destination, CancellationToken ct = default)
    {
        CloudNames.Check(name);
        await Background.Hop();
        var id = await FindIdAsync(name, ct) ?? throw new CloudStorageException(CloudProblem.NotFound, "The file is not in Saldo's Drive folder.");
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, Api + $"files/{id}?alt=media"), ct, HttpCompletionOption.ResponseHeadersRead);
        try
        {
            await response.Content.CopyToAsync(destination, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new CloudStorageException(CloudProblem.Offline, "The download from Drive was cut off.", ex);
        }
    }

    public async Task WriteAsync(string name, Stream content, CancellationToken ct = default)
    {
        CloudNames.Check(name);
        await Background.Hop();

        // The whole file must be sent in one request: its length has to be known.
        var body = content;
        MemoryStream? buffer = null;
        if (!content.CanSeek)
        {
            buffer = new MemoryStream();
            await content.CopyToAsync(buffer, ct);
            buffer.Position = 0;
            body = buffer;
        }

        try
        {
            var folder = await FolderIdAsync(ct);
            var existing = await FindIdAsync(name, ct);
            using var session = await SendAsync(
                () =>
                {
                    var request = existing is null
                        ? new HttpRequestMessage(HttpMethod.Post, Upload + "files?uploadType=resumable&fields=id")
                        : new HttpRequestMessage(HttpMethod.Patch, Upload + $"files/{existing}?uploadType=resumable&fields=id");
                    var metadata = existing is null
                        ? new DriveNewFile { Name = name, MimeType = "application/octet-stream", Parents = [folder] }
                        : new DriveNewFile { MimeType = "application/octet-stream" };
                    request.Content = Json(metadata, CloudJson.Default.DriveNewFile);
                    return request;
                },
                ct);

            var location = session.Headers.Location ?? throw new CloudStorageException(CloudProblem.Refused, "Drive did not open an upload session.");
            var start = body.Position;
            using var uploaded = await SendAsync(
                () =>
                {
                    body.Position = start;
                    var request = new HttpRequestMessage(HttpMethod.Put, location) { Content = new StreamContent(new NonClosingStream(body)) };
                    request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                    request.Content.Headers.ContentLength = body.Length - start;
                    return request;
                },
                ct);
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
        foreach (var file in (await ListDriveFilesAsync(ct)).Where(f => f.Name == name && f.Id is not null))
        {
            using var response = await SendAsync(
                () => new HttpRequestMessage(HttpMethod.Patch, Api + $"files/{file.Id}?fields=id") { Content = Json(new DriveTrash { Trashed = true }, CloudJson.Default.DriveTrash) },
                ct);
        }
    }

    private async Task<string?> FindIdAsync(string name, CancellationToken ct) =>
        (await ListDriveFilesAsync(ct)).Where(f => f.Name == name).MaxBy(f => f.ModifiedTime)?.Id;

    private async Task<List<DriveFile>> ListDriveFilesAsync(CancellationToken ct)
    {
        var folder = await FolderIdAsync(ct);
        var files = new List<DriveFile>();
        string? page = null;
        do
        {
            var url = Api + "files?pageSize=1000&spaces=drive&fields=nextPageToken,files(id,name,size,modifiedTime)&q="
                + Uri.EscapeDataString($"'{folder}' in parents and trashed = false and mimeType != '{FolderType}'")
                + (page is null ? string.Empty : "&pageToken=" + Uri.EscapeDataString(page));
            using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), ct);
            var list = await ReadAsync(response, CloudJson.Default.DriveFileList, ct);
            files.AddRange(list?.Files ?? []);
            page = list?.NextPageToken;
        }
        while (page is not null);

        return files;
    }

    /// <summary>The "Saldo" folder at the top of My Drive, made the first time.</summary>
    private async Task<string> FolderIdAsync(CancellationToken ct)
    {
        if (_folderId is { } known)
        {
            return known;
        }

        var query = $"name = '{FolderName}' and mimeType = '{FolderType}' and 'root' in parents and trashed = false";
        using (var response = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Get, Api + "files?spaces=drive&fields=files(id,name,modifiedTime)&q=" + Uri.EscapeDataString(query)),
            ct))
        {
            // drive.file shows Saldo only folders it made; the oldest is the one it uses.
            var found = (await ReadAsync(response, CloudJson.Default.DriveFileList, ct))?.Files?.Where(f => f.Id is not null).MinBy(f => f.ModifiedTime);
            if (found?.Id is { } id)
            {
                return _folderId = id;
            }
        }

        using var created = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Post, Api + "files?fields=id")
            {
                Content = Json(new DriveNewFile { Name = FolderName, MimeType = FolderType, Parents = ["root"] }, CloudJson.Default.DriveNewFile),
            },
            ct);
        var made = await ReadAsync(created, CloudJson.Default.DriveFile, ct);
        log.Info("Made Saldo's folder in Google Drive.");
        return _folderId = made?.Id ?? throw new CloudStorageException(CloudProblem.Refused, "Drive did not say which folder it made.");
    }

    /// <summary>
    /// Sends a request with a token; once more with a fresh token when it is refused (tokens last an
    /// hour); and turns every failure into a <see cref="CloudStorageException"/>.
    /// </summary>
    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> make, CancellationToken ct, HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        for (var attempt = 0; ; attempt++)
        {
            var token = await authorizer.GetAccessTokenAsync(renew: attempt > 0, ct);
            using var request = make();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            HttpResponseMessage response;
            try
            {
                response = await http.SendAsync(request, completion, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                throw new CloudStorageException(CloudProblem.Offline, "Google Drive could not be reached.", ex);
            }

            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            using (response)
            {
                if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
                {
                    continue;
                }

                var reasons = (await ReadErrorAsync(response, ct))?.Error?.Errors?.Select(e => e.Reason).OfType<string>().ToList() ?? [];
                var status = (int)response.StatusCode;
                throw new CloudStorageException(
                    response.StatusCode switch
                    {
                        HttpStatusCode.Unauthorized => CloudProblem.NotSignedIn,
                        HttpStatusCode.NotFound => CloudProblem.NotFound,
                        _ when reasons.Contains("storageQuotaExceeded") || reasons.Contains("quotaExceeded") && status == 403 => CloudProblem.Full,
                        _ when status is 429 or >= 500 || reasons.Any(r => r.Contains("RateLimit", StringComparison.OrdinalIgnoreCase)) => CloudProblem.Offline,
                        _ => CloudProblem.Refused,
                    },
                    $"Google Drive answered {status} ({string.Join(", ", reasons)}).");
            }
        }
    }

    private static async Task<DriveErrorResponse?> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return JsonSerializer.Deserialize(await response.Content.ReadAsStringAsync(ct), CloudJson.Default.DriveErrorResponse);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<T?> ReadAsync<T>(HttpResponseMessage response, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, CancellationToken ct)
    {
        try
        {
            return JsonSerializer.Deserialize(await response.Content.ReadAsStringAsync(ct), type);
        }
        catch (JsonException ex)
        {
            throw new CloudStorageException(CloudProblem.Refused, "Google Drive's answer could not be read.", ex);
        }
    }

    private static StringContent Json<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) =>
        new(JsonSerializer.Serialize(value, type), Encoding.UTF8, "application/json");
}
