namespace COMPEL.Configuration;

/// <summary>
///     The on-disk representation of "COMPEL.json": a single, self-describing configuration file in the format used by the legacy COMPEL.
///     Each setting carries its <c>Value</c> and a human-readable <c>Description</c>. The descriptions are written to the file when it is generated and ignored when it is read back, so they document the file without affecting how it binds.
/// </summary>
public sealed class ConfigurationFile
{
    public UserNameSetting UserName { get; set; } = new ();
    public PasswordSetting Password { get; set; } = new ();
    public InstancesSetting Instances { get; set; } = new ();
    public WarmInstancesTargetSetting WarmInstancesTarget { get; set; } = new ();
    public GatewaySetting Gateway { get; set; } = new ();
    public MasterServerSetting MasterServer { get; set; } = new ();
    public LocationSetting Location { get; set; } = new ();
    public ServerNamePrefixSetting ServerNamePrefix { get; set; } = new ();
    public UseProxySetting UseProxy { get; set; } = new ();
    public PortRangeOffsetSetting PortRangeOffset { get; set; } = new ();
    public RuntimeArtefactsPathSetting RuntimeArtefactsPath { get; set; } = new ();
    public CDNSetting CDN { get; set; } = new ();
    public CDNSynchronisationSetting CDNSynchronisation { get; set; } = new ();
    public ManagementInterfaceAuthenticationTokenSetting ManagementInterfaceAuthenticationToken { get; set; } = new ();
    public ManagementInterfacePortSetting ManagementInterfacePort { get; set; } = new ();
}

public sealed class UserNameSetting
{
    public string Value { get; set; } = "USERNAME";
    public string Description => "The name of the user which will host the match servers. This needs to match the name of a registered Project KONGOR user, so it can only contain letters, numbers, underscores, and hyphens.";
}

public sealed class PasswordSetting
{
    public string Value { get; set; } = "PASSWORD";
    public string Description => "The password of the user which will host the match servers. This needs to match the password of the registered Project KONGOR user set to host the match servers.";
}

public sealed class InstancesSetting
{
    public int Value { get; set; } = 1;
    public string Description => "The number of server instances to spawn. This must be between one and the number of logical processors COMPEL may use. The operating system schedules the instances across those processors.";
}

public sealed class WarmInstancesTargetSetting
{
    public int Value { get; set; } = 1;
    public string Description => "The number of server instances the match server manager keeps idle (warm and ready to host a match) at any time; the remaining instances are put to sleep to conserve resources and are woken on demand as idle instances are taken up by matches. This must be between zero and the value of 'Instances'. The default of one keeps a single warm spare, which is the match server manager's own default; raising it makes more instances immediately selectable in the game client, at the cost of the resources the additional warm instances consume.";
}

public sealed class GatewaySetting
{
    public string Value { get; set; } = "kongor.net";
    public string Description => "The address players reach the match servers at. Use 'kongor.net' for the official public gateway, 'localhost' for local development, 'PUBLIC' to auto-detect the public IP address, a LAN or public IP address, or a local or public host name to resolve.";
}

public sealed class MasterServerSetting
{
    public string Value { get; set; } = "https://api.kongor.net";
    public string Description => "Where COMPEL and its match server manager find the master server (NEXUS): a host name or an IP address with an optional port, without a path. With 'https://' in front of it, they reach the master server over HTTPS, which needs a certificate from a public authority; with 'http://' or nothing in front of it, they use plain HTTP. Use 'https://api.kongor.net' for the official public master server, or 'localhost:5555' for local development.";
}

public sealed class LocationSetting
{
    public string Value { get; set; } = "EU";
    public string Description => "In order for the server to be TMM-compatible, only the following values are valid: 'USW', 'USE', 'EU', 'AU', 'BR', 'RU', 'SEA', and 'NEWERTH', which makes the match servers available to matches from every region.";
}

public sealed class ServerNamePrefixSetting
{
    public string Value { get; set; } = "KONGOR ARENA";
    public string Description => "The base name of the match server instances. The name of each server instance will be the concatenation of this base name and the 1-based index of the instance.";
}

public sealed class UseProxySetting
{
    public bool Value { get; set; } = true;
    public string Description => "Whether to run COMPEL's built-in proxy in front of the match servers. When enabled, clients connect to public ports offset 10000 above the local server ports (21235 instead of 11235, for example); the proxy forwards them to the servers and authenticates each client with the challenge protocol required on that port range. Set to 'false' to make the local server ports public directly, without the proxy.";
}

public sealed class PortRangeOffsetSetting
{
    public int Value { get; set; }
    public string Description => "The offset from the start of the valid game/voice port ranges at which the game/voice ports to be used at runtime will start. It also moves the ping port and the match server manager's own port. The game/voice port ranges without the proxy are 11235-11335/11435-11535, and with the proxy they are 21235-21335/21435-21535.";
}

public sealed class RuntimeArtefactsPathSetting
{
    public string Value { get; set; } = "DEFAULT";
    public string Description => "The base directory beneath which the match server writes its runtime artefacts (its replays and logs). This value is either the 'DEFAULT' alias, which places artefacts in the host account's profile (its 'HON' directory on Windows and its '.HON' directory on Linux, where everything else is written), or a fully qualified path in which the same directory is used instead. This setting applies on every platform.";
}

public sealed class CDNSetting
{
    public string Value { get; set; } = "cdn.kongor.net";
    public string Description => "The base address or URL of the content delivery network from which the match server distribution is synchronised. Use 'cdn.kongor.net' for the official public CDN, 'localhost:5555/cdn' for local development, or a custom host name, IP address, or URL. An address without a scheme uses HTTPS, except for 'localhost', '127.0.0.1', and '[::1]' which use HTTP; prefix any other address that serves plain HTTP with 'http://'.";
}

public sealed class CDNSynchronisationSetting
{
    public bool Value { get; set; } = true;
    public string Description => "Whether to synchronise the match server distribution from the CDN on startup. Set to 'false' to skip the initial synchronisation for development and testing, in which case the existing local distribution is used; the '/sync' management endpoint can still trigger a synchronisation on demand.";
}

public sealed class ManagementInterfaceAuthenticationTokenSetting
{
    public string Value { get; set; } = "...";
    public string Description => "The bearer token that NEXUS and host operators must present to use the remote management endpoints (status, synchronisation, and instance lifecycle). Leave as '...' (or empty) to disable remote management. The management interface serves plain HTTP, so expose it only on a trusted network or behind a TLS-terminating reverse proxy; otherwise the token travels in cleartext.";
}

public sealed class ManagementInterfacePortSetting
{
    public int Value { get; set; } = 8080;
    public string Description => "The TCP port on which the HTTP management interface (the latency ping, the health checks, and the management endpoints) listens.";
}
