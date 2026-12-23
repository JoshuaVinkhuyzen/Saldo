using Saldo.Core.Cloud;
using Saldo.Core.Cloud.Sync;
using Saldo.Core.Cloud.WebDav;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>Backup and sync, whole, through a server of the user's own: the same as through Google Drive.</summary>
public sealed class WebDavSyncTests : IDisposable
{
    private readonly FakeWebDavServer _server = new();
    private readonly SyncTestCloud _cloud = new();

    private ServerLogin Login => new(_server.Address, FakeWebDavServer.UserName, FakeWebDavServer.Password);

    public void Dispose()
    {
        _cloud.Dispose();
        _server.Dispose();
    }

    [Fact]
    public async Task TwoDevices_KeepInStep_ThroughTheServer()
    {
        var pc = _cloud.Device("PC");
        var phone = _cloud.Device("Phone");
        var coffee = await pc.AddEntryAsync("Eating out", 3.5m, "Coffee");
        await pc.ConnectServerAsync(Login);
        await pc.SyncedAsync();
        await phone.ConnectServerAsync(Login);
        await phone.SyncedAsync();
        Assert.Equal(3.5m, (await phone.EntryAsync(coffee.Uid))!.Amount);

        phone.Later();
        await phone.EditAmountAsync(coffee.Uid, 4m);
        await phone.AddEntryAsync("Groceries", 20m);
        await phone.SyncedAsync();
        await pc.SyncedAsync();
        await phone.SyncedAsync();

        Assert.Equal(4m, (await pc.EntryAsync(coffee.Uid))!.Amount);
        Assert.Equal(2, await pc.CountEntriesAsync());
        await SyncTestCloud.AssertSameAsync(pc, phone);
        Assert.All(_server.Paths, path => Assert.StartsWith("/dav/Saldo/Saldo ", path, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ABackup_GoesUp_AndIsListed()
    {
        var pc = _cloud.Device("PC");
        await pc.AddEntryAsync("Groceries", 20m);
        await pc.ConnectServerAsync(Login);

        Assert.Equal(CloudBackupOutcome.Uploaded, await pc.Cloud.BackUpAsync(force: true));
        Assert.Single(await pc.Cloud.ListBackupsAsync());
    }

    [Fact]
    public async Task AwayFromHome_NothingHereChanges_AndItGoesThroughOnceBack()
    {
        var pc = _cloud.Device("PC");
        await pc.AddEntryAsync("Groceries", 20m);
        await pc.ConnectServerAsync(Login);
        await pc.SyncedAsync();
        var before = await pc.ViewAsync();

        _server.IsCaptivePortal = true;
        Assert.Equal(SyncOutcome.Failed, (await pc.SyncAsync()).Outcome);
        Assert.Equal(SyncIssue.Offline, pc.Sync.Status.Issue);
        Assert.Empty((await pc.ViewAsync()).Differences(before));

        _server.IsCaptivePortal = false;
        await pc.SyncedAsync();
        Assert.Null(pc.Sync.Status.Issue);
    }

    /// <summary>A device already on Google Drive (here the shared folder) stays on it, now that a server is possible too.</summary>
    [Fact]
    public async Task ADeviceAlreadyConnected_StaysWhereItIs_UntilAServerIsConnected()
    {
        var pc = _cloud.Device("PC");
        await pc.ConnectAsync();
        await pc.Cloud.BackUpAsync(force: true);

        Assert.Equal("Test", pc.Cloud.ConnectorId);
        Assert.True(pc.Cloud.IsReadyForSync);
        Assert.Empty(_server.Paths);

        // One place at a time: connecting the server lets go of the other, whose files stay.
        await pc.ConnectServerAsync(Login);
        Assert.Equal(WebDavConnector.ConnectorId, pc.Cloud.ConnectorId);
        Assert.False(pc.Connector.IsSignedIn);
        Assert.NotEmpty(await pc.Storage.ListAsync());

        await pc.Cloud.SignOutAsync();
        Assert.False(pc.Cloud.Status.IsConnected);
        Assert.Null(pc.Server.Account);
        Assert.Equal("Test", pc.Cloud.ConnectorId);
    }

    /// <summary>The password changed on the server: said once, and typing the new one carries on with the same passphrase.</summary>
    [Fact]
    public async Task ANewPasswordOnTheServer_IsTypedAgain_AndNothingElseIs()
    {
        var pc = _cloud.Device("PC");
        await pc.AddEntryAsync("Groceries", 20m);
        await pc.ConnectServerAsync(Login);
        _server.Accepts = "another one";

        Assert.Equal(CloudBackupOutcome.Failed, await pc.Cloud.BackUpAsync(force: true));
        Assert.Equal(CloudIssue.NotSignedIn, pc.Cloud.Status.Issue);

        await pc.Cloud.ConnectServerAsync(Login with { Password = "another one" });
        Assert.True(pc.Cloud.IsReadyForSync);
        Assert.Equal(CloudBackupOutcome.Uploaded, await pc.Cloud.BackUpAsync(force: true));
    }
}
