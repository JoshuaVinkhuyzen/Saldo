namespace Saldo.Core.Updates;

/// <summary>
/// A version as a release tag writes it ("v0.5.0") and as the app reports it ("0.5.0"), compared
/// number by number, so 0.10.0 is newer than 0.9.0. Anything that is not plain numbers separated by
/// dots (a "-beta" suffix, say) is not a version Saldo understands.
/// </summary>
public static class ReleaseVersion
{
    /// <summary>Reads "v0.5.0", "0.5.0" or "0.5". At most four numbers, none negative; a missing one counts as 0.</summary>
    public static bool TryParse(string? text, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return false;
        }

        if (trimmed[0] is 'v' or 'V')
        {
            trimmed = trimmed[1..];
        }

        var parts = trimmed.Split('.');
        if (parts.Length is < 2 or > 4)
        {
            return false;
        }

        var numbers = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length is 0 or > 6 || !parts[i].All(char.IsAsciiDigit))
            {
                return false;
            }

            numbers[i] = int.Parse(parts[i], System.Globalization.CultureInfo.InvariantCulture);
        }

        version = new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }

    /// <summary>The version as people say it: "0.5.0" (a fourth number only when it is not 0).</summary>
    public static string Format(Version version) =>
        version.Revision > 0 ? version.ToString() : $"{version.Major}.{version.Minor}.{version.Build}";
}
