using System.Text;
using Saldo.Core.Cloud;
using Saldo.Core.Cloud.Google;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// What every storage behind <see cref="ICloudStorage"/> must do, the same way: the folder storage
/// the tests and UI checks use, Google Drive (against a fake of its API), and WebDAV when it comes.
/// A new storage passes these before anything else uses it.
/// </summary>
public abstract class CloudStorageContractTests
{
    protected abstract ICloudStorage Storage { get; }

    private static MemoryStream Text(string text) => new(Encoding.UTF8.GetBytes(text));

    private async Task<string> ReadTextAsync(string name)
    {
        using var buffer = new MemoryStream();
        await Storage.ReadAsync(name, buffer);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    [Fact]
    public async Task ANewFolder_IsEmpty() => Assert.Empty(await Storage.ListAsync());

    [Fact]
    public async Task AFileWritten_IsListedAndReadBack()
    {
        await Storage.WriteAsync("Saldo backup 2026-11-22 09.30.00 UTC.saldo", Text("first"));

        var file = Assert.Single(await Storage.ListAsync());
        Assert.Equal("Saldo backup 2026-11-22 09.30.00 UTC.saldo", file.Name);
        Assert.Equal(5, file.Size);
        Assert.Equal("first", await ReadTextAsync(file.Name));
    }

    [Fact]
    public async Task WritingTheSameNameAgain_ReplacesIt_WithoutASecondFile()
    {
        await Storage.WriteAsync("a.saldo", Text("old"));
        await Storage.WriteAsync("a.saldo", Text("newer content"));

        Assert.Single(await Storage.ListAsync());
        Assert.Equal("newer content", await ReadTextAsync("a.saldo"));
    }

    [Fact]
    public async Task SeveralFiles_AreListedByName()
    {
        foreach (var name in new[] { "c.saldo", "a.saldo", "b.saldo" })
        {
            await Storage.WriteAsync(name, Text(name));
        }

        Assert.Equal(["a.saldo", "b.saldo", "c.saldo"], (await Storage.ListAsync()).Select(f => f.Name));
        Assert.Equal("b.saldo", await ReadTextAsync("b.saldo"));
    }

    [Fact]
    public async Task ADeletedFile_IsGone_AndDeletingAgainIsFine()
    {
        await Storage.WriteAsync("a.saldo", Text("x"));
        await Storage.WriteAsync("b.saldo", Text("y"));

        await Storage.DeleteAsync("a.saldo");
        await Storage.DeleteAsync("a.saldo");
        await Storage.DeleteAsync("never-there.saldo");

        Assert.Equal(["b.saldo"], (await Storage.ListAsync()).Select(f => f.Name));
    }

    [Fact]
    public async Task ReadingAMissingFile_IsNotFound()
    {
        var ex = await Assert.ThrowsAsync<CloudStorageException>(() => Storage.ReadAsync("missing.saldo", new MemoryStream()));
        Assert.Equal(CloudProblem.NotFound, ex.Problem);
    }

    [Fact]
    public async Task ALargeFile_GoesUpAndComesBackWhole()
    {
        var bytes = new byte[6 * 1024 * 1024 + 123];
        Random.Shared.NextBytes(bytes);

        await Storage.WriteAsync("large.saldo", new MemoryStream(bytes));

        using var back = new MemoryStream();
        await Storage.ReadAsync("large.saldo", back);
        Assert.Equal(bytes, back.ToArray());
    }

    [Fact]
    public async Task AStreamThatCannotSeek_IsWrittenAllTheSame()
    {
        await Storage.WriteAsync("piped.saldo", new OneWayStream(Encoding.UTF8.GetBytes("piped")));

        Assert.Equal("piped", await ReadTextAsync("piped.saldo"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a/b.saldo")]
    [InlineData("..\\b.saldo")]
    [InlineData(" padded.saldo")]
    [InlineData(".hidden")]
    public async Task NamesThatAreNotPlain_AreRefused(string name) =>
        await Assert.ThrowsAsync<ArgumentException>(() => Storage.WriteAsync(name, Text("x")));

    /// <summary>A stream that can only be read once, front to back, as from a pipe.</summary>
    private sealed class OneWayStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }
}

public sealed class FolderCloudStorageTests : CloudStorageContractTests, IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "SaldoCloud_" + Guid.NewGuid());

    public FolderCloudStorageTests()
    {
        Directory.CreateDirectory(_root);
        Folder = new FolderCloudStorage(_root);
    }

    private FolderCloudStorage Folder { get; }

    protected override ICloudStorage Storage => Folder;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task TheFiles_GoInASaldoFolder()
    {
        await Folder.WriteAsync("a.saldo", new MemoryStream([1, 2, 3]));

        Assert.True(File.Exists(Path.Combine(_root, "Saldo", "a.saldo")));
    }

    [Fact]
    public async Task AMissingFolder_StandsForNoConnection()
    {
        Directory.Delete(_root, recursive: true);

        Assert.Equal(CloudProblem.Offline, (await Assert.ThrowsAsync<CloudStorageException>(() => Folder.ListAsync())).Problem);
        Assert.Equal(CloudProblem.Offline, (await Assert.ThrowsAsync<CloudStorageException>(() => Folder.WriteAsync("a.saldo", new MemoryStream([1])))).Problem);
        Assert.False(Directory.Exists(_root));
    }

    [Fact]
    public async Task AWriteCutShort_LeavesTheOldFileAsItWas()
    {
        await Folder.WriteAsync("a.saldo", new MemoryStream("old"u8.ToArray()));

        await Assert.ThrowsAsync<CloudStorageException>(() => Folder.WriteAsync("a.saldo", new BreaksHalfway()));

        using var back = new MemoryStream();
        await Folder.ReadAsync("a.saldo", back);
        Assert.Equal("old"u8.ToArray(), back.ToArray());
        Assert.Equal(["a.saldo"], Directory.GetFiles(Folder.Folder).Select(Path.GetFileName));
    }

    private sealed class BreaksHalfway : Stream
    {
        private int _reads;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => 0; set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            _reads++ == 0 ? 1 : throw new IOException("The source broke off.");

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

/// <summary>Google Drive's storage against a fake of Drive's REST API: the same contract, and what only Drive has.</summary>
public sealed class GoogleDriveStorageTests : CloudStorageContractTests, IDisposable
{
    private readonly FakeDrive _drive = new();
    private readonly HttpClient _http;
    private readonly FakeAuthorizer _auth;
    private readonly GoogleDriveStorage _storage;

    public GoogleDriveStorageTests()
    {
        _http = new HttpClient(_drive);
        _auth = new FakeAuthorizer(_drive);
        _storage = new GoogleDriveStorage(_auth, _http, new ListLog());
    }

    protected override ICloudStorage Storage => _storage;

    public void Dispose() => _http.Dispose();

    [Fact]
    public async Task OneSaldoFolder_IsMade_AndFoundAgainByAnotherCopy()
    {
        await _storage.WriteAsync("a.saldo", new MemoryStream([1]));
        var other = new GoogleDriveStorage(_auth, _http, new ListLog());

        Assert.Single(await other.ListAsync());
        Assert.Equal(1, _drive.FoldersNamedSaldo);
    }

    [Fact]
    public async Task ADeletedFile_GoesToDrivesBin()
    {
        await _storage.WriteAsync("a.saldo", new MemoryStream([1]));

        await _storage.DeleteAsync("a.saldo");

        Assert.Equal(["a.saldo"], _drive.TrashedNames);
        Assert.Empty(await _storage.ListAsync());
    }

    [Fact]
    public async Task AnExpiredToken_IsRenewedOnce_AndTheCallGoesThrough()
    {
        await _storage.WriteAsync("a.saldo", new MemoryStream([1]));
        _drive.ValidToken = "token-2";

        Assert.Single(await _storage.ListAsync());
        Assert.Equal(1, _auth.Renewals);
    }

    [Fact]
    public async Task ATokenRefusedEvenWhenNew_IsNotSignedIn()
    {
        var renewing = new GoogleDriveStorage(new StuckAuthorizer(), _http, new ListLog());

        Assert.Equal(CloudProblem.NotSignedIn, (await Assert.ThrowsAsync<CloudStorageException>(() => renewing.ListAsync())).Problem);
    }

    [Fact]
    public async Task NoConnection_IsOffline()
    {
        _drive.Unreachable = true;

        Assert.Equal(CloudProblem.Offline, (await Assert.ThrowsAsync<CloudStorageException>(() => _storage.ListAsync())).Problem);
    }

    [Fact]
    public async Task AFullDrive_IsFull_AndAServerFault_IsTryAgainLater()
    {
        await _storage.ListAsync();
        _drive.FailWith = System.Net.HttpStatusCode.Forbidden;
        Assert.Equal(CloudProblem.Full, (await Assert.ThrowsAsync<CloudStorageException>(() => _storage.WriteAsync("a.saldo", new MemoryStream([1])))).Problem);

        _drive.FailWith = System.Net.HttpStatusCode.InternalServerError;
        Assert.Equal(CloudProblem.Offline, (await Assert.ThrowsAsync<CloudStorageException>(() => _storage.ListAsync())).Problem);
    }

    [Fact]
    public async Task TheAccount_IsTheEmailAddress() =>
        Assert.Equal("someone@example.com", await _storage.GetAccountAsync());

    [Fact]
    public async Task SignedOut_IsNotSignedIn()
    {
        _auth.HasSignIn = false;

        Assert.Equal(CloudProblem.NotSignedIn, (await Assert.ThrowsAsync<CloudStorageException>(() => _storage.ListAsync())).Problem);
    }

    /// <summary>Always hands out the same token, which the drive refuses.</summary>
    private sealed class StuckAuthorizer : IGoogleAuthorizer
    {
        public bool IsAvailable => true;

        public bool HasSignIn => true;

        public Task SignInAsync(CancellationToken ct = default) => Task.CompletedTask;

        public Task<string> GetAccessTokenAsync(bool renew, CancellationToken ct = default) => Task.FromResult("refused");

        public Task SignOutAsync(CancellationToken ct = default) => Task.CompletedTask;
    }
}
