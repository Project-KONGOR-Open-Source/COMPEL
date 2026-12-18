namespace COMPEL.Endpoints;

/// <summary>
///     The response to a latency probe against the management interface.
/// </summary>
public sealed record PingResponse(string Application, string Version, long ServerTimeUnixMilliseconds);

/// <summary>
///     The game, voice, ping, and match server manager ports the match server manager has been allocated. Local ports are what the servers bind; public ports are what clients connect to (equal to the local ports unless the proxy is enabled).
/// </summary>
public sealed record PortAllocationResponse
(
    int GameStart, int GameEnd,
    int VoiceStart, int VoiceEnd,
    int PublicGameStart, int PublicGameEnd,
    int PublicVoiceStart, int PublicVoiceEnd,
    int PingPort,
    int ManagerPort
);

/// <summary>
///     A snapshot of the match server manager's configuration and runtime state.
/// </summary>
public sealed record StatusResponse
(
    string Application,
    string Version,
    string ServerNamePrefix,
    string Location,
    string? ServerAddress,
    int Instances,
    bool UseProxy,
    int PortRangeOffset,
    PortAllocationResponse Ports,
    string DistributionVersion,
    string SynchronisationState,
    bool ManagerRunning,
    bool ProxyRunning,
    bool? PingResponderBound,
    int ProxyFailedForwarderCount,
    long ProxyDroppedDatagramCount,
    bool ProxyIsUnderAttack,
    double UptimeSeconds
);

/// <summary>
///     The outcome of a lifecycle action (synchronise, start, stop, or restart) requested against the management interface.
/// </summary>
public sealed record ActionResponse(string Action, bool Accepted, string Detail);
