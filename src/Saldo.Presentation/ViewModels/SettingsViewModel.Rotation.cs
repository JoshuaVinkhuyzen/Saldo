using CommunityToolkit.Mvvm.ComponentModel;
using Saldo.Core.Services;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// Settings → General → Screen (0.5.0): which way up a phone shows Saldo. Shown only where the
/// screen can turn (<see cref="IPlatformService.CanRotate"/>); like the theme, a choice applies at
/// once and is remembered.
/// </summary>
public partial class SettingsViewModel
{
    private bool _loadingRotation;

    /// <summary>A phone or a tablet: the Screen card is shown.</summary>
    public bool CanRotate => _platform.CanRotate;

    /// <summary>Which way up Saldo is shown: Portrait until the user chooses otherwise.</summary>
    [ObservableProperty]
    private ScreenRotation _rotation = ScreenRotation.Portrait;

    /// <summary>Puts the stored rotation into the pills, without that counting as a choice.</summary>
    private async Task ShowRotationAsync()
    {
        if (!CanRotate)
        {
            return;
        }

        var stored = ScreenRotations.Parse(await _settings.GetAsync(SettingKeys.ScreenRotation));
        _loadingRotation = true;
        try
        {
            Rotation = stored;
        }
        finally
        {
            _loadingRotation = false;
        }
    }

    partial void OnRotationChanged(ScreenRotation value)
    {
        if (_loadingRotation || !CanRotate)
        {
            return;
        }

        _platform.Rotate(value);
        Remember(SettingKeys.ScreenRotation, value.ToString());
    }
}
