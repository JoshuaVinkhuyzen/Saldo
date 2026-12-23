namespace Saldo.Core.Entities;

/// <summary>Flexible key/value store for settings; the keys live in <c>SettingKeys</c>.</summary>
public class AppSetting
{
    public required string Key { get; set; }

    public required string Value { get; set; }

    /// <summary>When the value last changed; set on save.</summary>
    public DateTime ModifiedUtc { get; set; }
}
