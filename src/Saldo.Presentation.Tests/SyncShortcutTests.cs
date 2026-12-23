using Saldo.Core.Cloud;
using Saldo.Core.Tests.TestSupport;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// Ctrl+S (after 0.6.0): syncs now, as Sync now does, and says how it went; asks how to join where
/// sync always asks; and, with sync not set up, says how to set it up rather than nothing.
/// </summary>
public class SyncShortcutTests : ViewModelTest
{
    private static CloudSyncViewModel Sync(SyncTestDevice device, FakeDialogService dialogs) =>
        new(device.Sync, dialogs, new Saldo.Core.Formatting.ValueFormatter(Saldo.Core.Formatting.FormatSettings.Default), device.Cloud)
        {
            SyncedNoticeTime = TimeSpan.FromMilliseconds(50),
        };

    [Fact]
    public async Task NotSetUp_SaysHowToSetItUp_AndOpenSettingsGoesThere()
    {
        using var cloud = new SyncTestCloud();
        var device = cloud.Device("DESKTOP");
        var sync = Sync(device, Dialogs);
        var toSettings = 0;
        sync.SettingsRequested += (_, _) => toSettings++;

        Dialogs.ConfirmAnswer = false;
        await sync.SyncFromShortcutCommand.ExecuteAsync(null);
        var asked = Assert.Single(Dialogs.Questions);
        Assert.Equal("Sync isn't set up", asked.Title);
        Assert.Contains("Settings → Data", asked.Message, StringComparison.Ordinal);
        Assert.Equal("Open Settings", asked.ConfirmText);
        Assert.Equal(0, toSettings);

        Dialogs.ConfirmAnswer = true;
        await sync.SyncFromShortcutCommand.ExecuteAsync(null);
        Assert.Equal(1, toSettings);
        Assert.Empty(cloud.SyncFiles());
    }

    [Fact]
    public async Task SetUp_SyncsNow_AndSaysSyncedForAMoment()
    {
        using var cloud = new SyncTestCloud();
        var device = cloud.Device("DESKTOP");
        await device.ConnectAsync();
        await device.AddEntryAsync("Food", 12.50m);
        var sync = Sync(device, Dialogs);

        await sync.SyncFromShortcutCommand.ExecuteAsync(null);

        Assert.Single(cloud.SyncFiles());
        Assert.NotNull(device.Sync.Status.LastSyncUtc);
        Assert.Empty(Dialogs.Questions);
        Assert.Empty(Dialogs.Messages);
        await Until.TrueAsync(sync, () => !sync.ShowsIndicator, "the Synced notice goes away");
        Assert.Equal(string.Empty, sync.IndicatorText);
    }

    [Fact]
    public async Task TheSyncedNotice_ShowsRightAfter()
    {
        using var cloud = new SyncTestCloud();
        var device = cloud.Device("DESKTOP");
        await device.ConnectAsync();
        var sync = Sync(device, Dialogs);
        sync.SyncedNoticeTime = TimeSpan.FromSeconds(10);

        await sync.SyncFromShortcutCommand.ExecuteAsync(null);

        Assert.True(sync.ShowsIndicator);
        Assert.Equal("Synced", sync.IndicatorText);
        Assert.False(sync.NeedsAttention);
    }

    [Fact]
    public async Task BothSidesHoldData_AsksHowToJoin_Once()
    {
        using var cloud = new SyncTestCloud();
        var desktop = cloud.Device("DESKTOP");
        await desktop.ConnectAsync();
        await desktop.AddEntryAsync("Food", 12.50m);
        await desktop.SyncedAsync();

        var phone = cloud.Device("PHONE");
        await phone.ConnectAsync();
        await phone.AddEntryAsync("Rent", 800m);
        var sync = Sync(phone, Dialogs);

        await sync.SyncFromShortcutCommand.ExecuteAsync(null);

        Assert.IsType<SyncJoinViewModel>(Assert.Single(Dialogs.Shown));
        Assert.True(sync.NeedsChoice);
        Assert.Equal(1, await phone.CountEntriesAsync());
    }

    [Fact]
    public async Task NoConnection_SaysSo()
    {
        using var cloud = new SyncTestCloud();
        var device = cloud.Device("DESKTOP");
        await device.ConnectAsync();
        var sync = Sync(device, Dialogs);
        device.Storage.FailEverything = CloudProblem.Offline;

        await sync.SyncFromShortcutCommand.ExecuteAsync(null);

        var (title, message) = Assert.Single(Dialogs.Messages);
        Assert.Equal("Sync didn't go through", title);
        Assert.Contains("no connection", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithADialogUp_NothingHappens()
    {
        using var cloud = new SyncTestCloud();
        var device = cloud.Device("DESKTOP");
        await device.ConnectAsync();
        var sync = Sync(device, Dialogs);
        Dialogs.IsDialogOpen = true;

        await sync.SyncFromShortcutCommand.ExecuteAsync(null);

        Assert.Empty(cloud.SyncFiles());
        Assert.Empty(Dialogs.Questions);
    }
}
