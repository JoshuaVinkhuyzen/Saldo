namespace Saldo.Presentation.Services;

/// <summary>
/// Which way up a phone shows Saldo (0.5.0): a setting where the device can turn
/// (<see cref="IPlatformService.CanRotate"/>), stored as <see cref="Saldo.Core.Services.SettingKeys.ScreenRotation"/>.
/// </summary>
public enum ScreenRotation
{
    /// <summary>Upright, however the phone is held: the default, as in 0.4.0.</summary>
    Portrait,

    /// <summary>On its side, either way round.</summary>
    Landscape,

    /// <summary>As the phone is held, unless the phone's own rotation lock is on.</summary>
    FollowDevice,
}

public static class ScreenRotations
{
    /// <summary>The stored rotation, or <see cref="ScreenRotation.Portrait"/> when there is none or it is not one Saldo knows.</summary>
    public static ScreenRotation Parse(string? stored) =>
        Enum.TryParse<ScreenRotation>(stored, ignoreCase: true, out var rotation) && Enum.IsDefined(rotation)
            ? rotation
            : ScreenRotation.Portrait;
}
