namespace Saldo.Core.Services;

public static class SettingKeys
{
    public const string EmergencyFundMonths = "EmergencyFundMonths";

    /// <summary>Light, Dark or Midnight.</summary>
    public const string Theme = "Appearance.Theme";

    /// <summary>The interface language, as a culture tag ("en", "nl").</summary>
    public const string Language = "Appearance.Language";

    /// <summary>Which way up a phone shows Saldo: Portrait (the default), Landscape or FollowDevice.</summary>
    public const string ScreenRotation = "Appearance.Rotation";

    /// <summary>Set once the first-run setup has been completed or skipped.</summary>
    public const string SetupCompleted = "Setup.Completed";

    /// <summary>Set once the amounts written by version 0.1 have been rounded and capped; see <see cref="IEntryService.TidyStoredAmountsAsync"/>.</summary>
    public const string AmountsTidied = "Data.AmountsTidied";

    /// <summary>Whether each page shows its short guide the first time it is opened.</summary>
    public const string GuidesEnabled = "Guide.Enabled";

    /// <summary>Prefix for "this page's guide has been seen": Guide.Seen.Ledger, Guide.Seen.Analytics, …</summary>
    public const string GuideSeenPrefix = "Guide.Seen.";

    /// <summary>Whether the user asked, at setup, to back up to Google Drive once that exists.</summary>
    public const string GoogleDriveWanted = "Sync.GoogleDriveWanted";

    /// <summary>
    /// Where Settings → Data's Back up now goes while Google Drive is connected: "Both" (missing
    /// means so), "Device" or "Cloud". This device's own choice: never exported.
    /// </summary>
    public const string BackupDestination = "Backups.Destination";

    /// <summary>Whether Saldo asks GitHub for the newest version when it starts; on unless set to false.</summary>
    public const string CheckForUpdates = "Updates.CheckOnStart";

    /// <summary>The version the user chose not to be told about again ("0.6.0"); empty or missing means none.</summary>
    public const string SkippedUpdate = "Updates.SkippedVersion";

    /// <summary>The random number this Saldo's vote for OneDrive goes with, made at the first try; the relay counts it once.</summary>
    public const string OneDriveVoteId = "Votes.OneDriveId";

    /// <summary>Whether this Saldo's vote for OneDrive was counted. Neither key is synced or exported.</summary>
    public const string OneDriveVoted = "Votes.OneDrive";

    /// <summary>Whether one-off big expenses count towards the emergency fund.</summary>
    public const string EmergencyFundIncludeOneOffs = "EmergencyFund.IncludeOneOffs";

    /// <summary>The savings account's yearly rate now, in percent; empty or missing means none. For looking ahead only.</summary>
    public const string SavingsRate = "Savings.Rate";

    /// <summary>How many years ahead the investment projection looks.</summary>
    public const string ProjectionYears = "Investments.ProjectionYears";

    /// <summary>The three projection rates, in percent a year.</summary>
    public const string ConservativeRate = "Investments.ConservativeRate";

    public const string ExpectedRate = "Investments.ExpectedRate";

    public const string AggressiveRate = "Investments.AggressiveRate";

    // Format settings: one key per part, so each can change independently.
    public const string CurrencySymbol = "Format.CurrencySymbol";

    public const string CurrencyCode = "Format.CurrencyCode";

    public const string SymbolBeforeAmount = "Format.SymbolBeforeAmount";

    public const string SpaceBetweenSymbolAndAmount = "Format.SpaceBetweenSymbolAndAmount";

    public const string DecimalSeparator = "Format.DecimalSeparator";

    public const string GroupSeparator = "Format.GroupSeparator";

    public const string DateFormat = "Format.DateFormat";

    /// <summary>The day a week starts on, as its English name ("Monday"); missing means Monday.</summary>
    public const string FirstDayOfWeek = "Format.FirstDayOfWeek";
}
