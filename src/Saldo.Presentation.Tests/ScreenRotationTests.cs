using Saldo.Core.Diagnostics;
using Saldo.Core.Services;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// Settings → General → Screen (0.5.0): which way up a phone shows Saldo. Offered only where the
/// screen can turn; a choice is applied at once and remembered, and Portrait is the default.
/// </summary>
public sealed class ScreenRotationTests : ViewModelTest
{
    private async Task<SettingsViewModel> PageAsync()
    {
        var page = new SettingsViewModel(
            new FormatSettingsService(Db.Settings), Format, Db.Settings, Db.Backups, Dialogs, Platform, Theme,
            Db.Paths, new StartupState(), NullLog.Instance, Clock, new CategoryManagementViewModel(Db.Categories));
        await page.ActivateAsync();
        return page;
    }

    [Fact]
    public async Task OnWindows_TheScreenSettingIsNotOffered_AndNothingTurns()
    {
        var page = await PageAsync();

        Assert.False(page.CanRotate);
        page.Rotation = ScreenRotation.Landscape;

        Assert.Empty(Platform.Rotations);
        Assert.Null(await Db.Settings.GetAsync(SettingKeys.ScreenRotation));
    }

    [Fact]
    public async Task OnAPhone_ItIsOffered_AndStartsAtPortrait()
    {
        Platform.CanRotate = true;
        var page = await PageAsync();

        Assert.True(page.CanRotate);
        Assert.Equal(ScreenRotation.Portrait, page.Rotation);
        Assert.Empty(Platform.Rotations);
    }

    [Theory]
    [InlineData(ScreenRotation.Landscape)]
    [InlineData(ScreenRotation.FollowDevice)]
    [InlineData(ScreenRotation.Portrait)]
    public async Task AChoice_IsAppliedAtOnce_AndRemembered(ScreenRotation choice)
    {
        Platform.CanRotate = true;
        var page = await PageAsync();
        if (choice == ScreenRotation.Portrait)
        {
            page.Rotation = ScreenRotation.Landscape;
        }

        page.Rotation = choice;

        Assert.Equal(choice, Platform.Rotations[^1]);
        Assert.Equal(choice.ToString(), await StoredAsync(choice.ToString()));
    }

    /// <summary>The stored rotation once it reads <paramref name="expected"/>, or what it reads after a while: the setting is written in the background.</summary>
    private async Task<string?> StoredAsync(string expected)
    {
        string? stored = null;
        for (var attempt = 0; attempt < 100 && stored != expected; attempt++)
        {
            stored = await Db.Settings.GetAsync(SettingKeys.ScreenRotation);
            if (stored != expected)
            {
                await Task.Delay(50);
            }
        }

        return stored;
    }

    [Fact]
    public async Task OnTheNextVisit_TheStoredChoiceIsShown_WithoutBeingAppliedAgain()
    {
        Platform.CanRotate = true;
        await Db.Settings.SetAsync(SettingKeys.ScreenRotation, nameof(ScreenRotation.FollowDevice));

        var page = await PageAsync();

        Assert.Equal(ScreenRotation.FollowDevice, page.Rotation);
        Assert.Empty(Platform.Rotations);
    }

    [Theory]
    [InlineData(null, ScreenRotation.Portrait)]
    [InlineData("", ScreenRotation.Portrait)]
    [InlineData("Sideways", ScreenRotation.Portrait)]
    [InlineData("7", ScreenRotation.Portrait)]
    [InlineData("Landscape", ScreenRotation.Landscape)]
    [InlineData("followdevice", ScreenRotation.FollowDevice)]
    public void AStoredValue_IsReadLeniently_AndAnythingUnknownIsPortrait(string? stored, ScreenRotation expected) =>
        Assert.Equal(expected, ScreenRotations.Parse(stored));
}
