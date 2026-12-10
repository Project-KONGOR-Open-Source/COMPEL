namespace COMPEL.Services.Supervision;

/// <summary>
///     Decides whether COMPEL ends the match server manager and its match servers once its host has stopped.
/// </summary>
internal static class HostEnd
{
    /// <summary>
    ///     Returns <see langword="true"/> after a stop. Returns <see langword="false"/> when the host's wait threw or a hosted service faulted, which leaves the match server manager and its match servers running, as after any crash.
    /// </summary>
    public static bool EndsEverything(bool waitThrew, bool anyHostedServiceFaulted)
        => waitThrew is false && anyHostedServiceFaulted is false;
}
