using System.Runtime.InteropServices;
using System.Text;

namespace Saldo.Desktop;

/// <summary>Windows' home location (the user's GeoID), which is not the region of the user's culture.</summary>
internal static class HomeLocation
{
    private const int GeoClassNation = 16;
    private const uint GeoIso2 = 4;

    [DllImport("kernel32.dll")]
    private static extern int GetUserGeoID(int geoClass);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetGeoInfoW(int location, uint geoType, StringBuilder? geoData, int count, ushort language);

    /// <summary>The home location's two-letter ISO 3166 code ("NL"), or null when Windows has none or says something else.</summary>
    public static string? IsoCode()
    {
        try
        {
            var geoId = GetUserGeoID(GeoClassNation);
            if (geoId <= 0)
            {
                return null;
            }

            var code = new StringBuilder(8);
            return GetGeoInfoW(geoId, GeoIso2, code, code.Capacity, 0) > 0 ? Clean(code.ToString()) : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Two letters, upper-cased; anything else (a region with no country code) is nothing.</summary>
    internal static string? Clean(string? code) =>
        code is { Length: 2 } && char.IsAsciiLetter(code[0]) && char.IsAsciiLetter(code[1]) ? code.ToUpperInvariant() : null;
}
