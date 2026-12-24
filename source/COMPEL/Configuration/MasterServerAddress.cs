namespace COMPEL.Configuration;

/// <summary>
///     Reads the "MasterServer" setting, whose optional scheme says whether the master server is reached over HTTPS.
/// </summary>
public static class MasterServerAddress
{
    private const string HTTPScheme  = "http://";
    private const string HTTPSScheme = "https://";

    /// <summary>
    ///     Returns <see langword="true"/> only when the setting begins with "https://", in any letter case.
    /// </summary>
    public static bool UsesHTTPS(string setting) => setting.StartsWith(HTTPSScheme, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    ///     The setting without its scheme, since the match server manager takes its addresses without one.
    /// </summary>
    public static string HostAndPort(string setting)
    {
        if (UsesHTTPS(setting))
            return setting[HTTPSScheme.Length..];

        return setting.StartsWith(HTTPScheme, StringComparison.OrdinalIgnoreCase) ? setting[HTTPScheme.Length..] : setting;
    }
}
