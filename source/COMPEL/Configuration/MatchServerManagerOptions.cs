namespace COMPEL.Configuration;

/// <summary>
///     The host-supplied configuration that governs how COMPEL launches and supervises the Heroes Of Newerth match server manager.
///     These, except <see cref="Processors"/>, are the cross-platform equivalents of the keys that the legacy COMPEL stored in its "COMPEL.json" file.
/// </summary>
public sealed class MatchServerManagerOptions
{
    /// <summary>
    ///     The name of the Project KONGOR user which will host the game servers.
    /// </summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    ///     The password of the Project KONGOR user which will host the game servers.
    /// </summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>
    ///     The number of server instances to spawn. Must be between one and the number of logical processors COMPEL may use.
    /// </summary>
    public int Instances { get; set; } = 1;

    /// <summary>
    ///     The number of server instances the match server manager keeps idle (warm and ready to host) at any time; the remaining instances are put to sleep and woken on demand. Must be between zero and <see cref="Instances"/>.
    /// </summary>
    public int WarmInstancesTarget { get; set; } = 1;

    /// <summary>
    ///     The address players reach the match servers at: "localhost" for local development, "PUBLIC" to auto-detect the public IP address, a LAN or public IP address, or a host name to resolve.
    /// </summary>
    public string Gateway { get; set; } = "kongor.net";

    /// <summary>
    ///     Where COMPEL and its match server manager find the master server: a host name or an IP address with an optional port, without a path.
    ///     With "https://" in front of it, they reach the master server over HTTPS; with "http://" or nothing in front of it, they use plain HTTP.
    /// </summary>
    public string MasterServer { get; set; } = "https://api.kongor.net";

    /// <summary>
    ///     The server region. In order for the server to be TMM-compatible, only the values "USW", "USE", "EU", "AU", "BR", "RU", "SEA", and "NEWERTH" are valid.
    /// </summary>
    public string Location { get; set; } = "EU";

    /// <summary>
    ///     The base name of the game server instances. The match server manager appends the one-based index of each instance to this base name.
    /// </summary>
    public string ServerNamePrefix { get; set; } = "KONGOR ARENA";

    /// <summary>
    ///     Whether to run the proxy in front of the game servers. The proxy exposes public ports offset by <see cref="PortPlan.ProxyPublicOffset"/>, forwards them to the local server ports, and authenticates clients with the challenge protocol they require on that port range.
    /// </summary>
    public bool UseProxy { get; set; } = true;

    /// <summary>
    ///     The offset from the start of the valid game and voice port ranges at which the ports used at runtime begin.
    /// </summary>
    public int PortRangeOffset { get; set; }

    /// <summary>
    ///     The base directory beneath which the match server manager and servers write their runtime artefacts (replays and logs). This value is either the alias "DEFAULT" or a fully qualified path in which the same directory is used instead.
    ///     "DEFAULT" places the artefacts in the host account's profile (its "HON" directory on Windows and its ".HON" directory on Linux), which is where Heroes Of Newerth writes everything else.
    ///     This applies on every platform.
    /// </summary>
    public string RuntimeArtefactsPath { get; set; } = "DEFAULT";

    /// <summary>
    ///     The processors COMPEL may use, which the match server manager and its match servers inherit.
    ///     These come from COMPEL's own processor affinity, not from its configuration file, so an operator restricts them by starting COMPEL with a processor affinity.
    /// </summary>
    public IReadOnlyList<int> Processors { get; set; } = [];
}
