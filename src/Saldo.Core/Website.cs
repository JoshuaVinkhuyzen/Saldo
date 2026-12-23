namespace Saldo.Core;

/// <summary>Saldo's own web pages (the <c>website</c> folder in the repository).</summary>
public static class Website
{
    /// <summary>
    /// The home page's address, with no slash at the end. Null would leave the link out of
    /// Settings → Help. Google's sign-in asks for the pages and for this link in the app
    /// (docs/google-drive-setup.md, step 7), so they must stay online.
    /// </summary>
    public static string? Address { get; } = "https://saldo.joshuascomputerhulp.nl";

    /// <summary>The privacy policy's page, or null while there is no website.</summary>
    public static string? PrivacyPolicy => Address is null ? null : $"{Address}/privacy";
}
