namespace COMPEL.Services.Supervision;

/// <summary>
///     Builds the command-line arguments passed to the match server manager, faithfully reproducing the configuration flags the legacy COMPEL set via its "-execute" string.
/// </summary>
public static class ManagerArguments
{
    private const int ProcessorSetLength = 128; // The Size Of The "cpu_set_t" The Match Server Manager Uses, In Bytes

    [DllImport("libc", EntryPoint = "sched_getaffinity", SetLastError = true)]
    private static extern int GetAffinity(int processID, nuint processorSetLength, byte[] processorSet);

    /// <summary>
    ///     The processors a processor affinity mask allows, by index, in ascending order.
    ///     Each byte of the mask holds eight processors, with the first processor in the lowest bit of the first byte.
    /// </summary>
    public static IReadOnlyList<int> AllowedProcessors(byte[] affinityMask)
        => [.. Enumerable.Range(0, affinityMask.Length * 8).Where(processor => ((affinityMask[processor / 8] >> (processor % 8)) & 1) is 1)];

    /// <summary>
    ///     The processors the kernel lets COMPEL use, from the system call the match server manager makes, so both always name the same processors.
    ///     Unlike <see cref="Process.ProcessorAffinity"/>, it holds those above the 64th too, and unlike "/proc/self/status", it leaves out those that are not online.
    /// </summary>
    public static IReadOnlyList<int> AllowedProcessorsOnLinux()
    {
        byte[] processorSet = new byte[ProcessorSetLength];

        if (GetAffinity(0, ProcessorSetLength, processorSet) != 0)
            throw new InvalidOperationException($"Cannot Read The Processors COMPEL May Use ({new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message})");

        return AllowedProcessors(processorSet);
    }

    /// <summary>
    ///     Builds the argument vector for launching the match server manager: "-manager", "-noconfig", "-mod", "base;game;KONGOR/configuration;KONGOR/updates;KONGOR/extensions;server-manager", "-config", "\"directory\"", "-execute", "\"Set ...;Set ...\"", "-masterserver", "host:port", "-ascensionserver", "host:port", "-https" (only when the master server is reached over HTTPS), "-survivors", "process,process,…" (only when there are survivors), "-controlplane".
    ///     Every value in the "-execute" payload is escaped with <see cref="ConsoleEscaping.Escape"/>, so any character a value holds reaches the match server manager as written.
    ///     The "-execute" payload carries its own literal double quotes because Heroes Of Newerth re-tokenises its command line and requires them; the caller passes the vector verbatim (via <see cref="ProcessStartInfo.ArgumentList"/> on Linux, or joined into <see cref="ProcessStartInfo.Arguments"/> on Windows) so those quotes survive to the process on both platforms.
    /// </summary>
    public static string[] Build(MatchServerManagerOptions options, PortPlan ports, string serverAddress, string masterServerHostAndPort, bool useHTTPS, string artefactsDirectory, IReadOnlyList<int> survivors)
    {
        // The Order Of These Settings Is Immaterial: Each "Set" Command Is Applied Independently By The Match Server Manager
        Dictionary<string, string> settings = new ()
        {
            // The Match Server Manager Opens This Port Itself And Exits When It Cannot
            ["man_port"]                = ports.ManagerPort.ToString(),

            // Append ":" So Game Server Instances Can Be Mapped To An Account Name, For Example "KONGOR:1" And "KONGOR:2"; The Match Server Manager Appends An Incremental Index To This Value
            ["man_masterLogin"]         = options.UserName + ":",
            ["man_masterPassword"]      = options.Password,
            ["man_numSlaveAccounts"]    = options.Instances.ToString(),
            ["man_startServerPort"]     = ports.LocalGameStart.ToString(),
            ["man_endServerPort"]       = ports.LocalGameEnd.ToString(),

            // Historically Misnamed: This Is Effectively "man_voiceStartPort"; No Proxy Is Involved In The Match Server Manager's Voice Port Allocation
            ["man_voiceProxyStartPort"] = ports.LocalVoiceStart.ToString(),
            ["man_voiceProxyEndPort"]   = ports.LocalVoiceEnd.ToString(),

            ["man_maxServers"]          = options.Processors.Count.ToString(),
            ["man_idleTarget"]          = options.WarmInstancesTarget.ToString(),
            ["man_enableProxy"]         = options.UseProxy ? "true" : "false",
            ["man_broadcastSlaves"]     = "true",
            ["man_autoServersPerCPU"]   = "1",
            ["man_allowCPUs"]           = string.Join(',', options.Processors),

            // Shorten The Match Server Manager's Re-Authentication Retry Interval From Its Five-Minute Default
            // The Match Server Manager Re-Authenticates With The Master Server Only While It Is Disconnected From The Chat Server, So Lowering This Lets It Recover A Fresh Registration And Reconnect Within About Half A Minute After A Dropped Connection Instead Of Waiting Out The Default Cycle, At No Steady-State Cost
            // The Value Is In Milliseconds
            ["man_reauthFrequency"]     = "30000",

            // Enables On-Demand Replay Uploads
            ["man_uploadToS3OnDemand"]  = "1",

            // Disables Partial Replay Uploads
            ["man_uploadToCDNOnDemand"] = "0",

            // Any Server Configuration Options Other Than The Following Are Ignored By The Match Server Manager
            ["svr_name"]                = options.ServerNamePrefix,
            // The Validator Accepts The Location In Any Case, But The Master Server Compares Regions Exactly
            ["svr_location"]            = options.Location.ToUpperInvariant(),
            ["svr_ip"]                  = serverAddress,

            // Leaves The Match Server Manager's CPU To The Operating System, As Every HON Process Does, And The Match Servers It Starts Are Not Pinned Either
            ["host_affinity"]           = "-1",

            ["upd_checkForUpdates"]     = "false",

            // The Port On Which COMPEL Answers Master-Server Pings; The Match Server Manager Ignores This Value; COMPEL Binds It Itself
            ["svr_port"]                = ports.PingPort.ToString()
        };

        string execute = string.Join(';', settings.Select(setting => $"Set {setting.Key} {ConsoleEscaping.Escape(setting.Value)}"));

        return
        [
            "-manager",
            "-noconfig",

            // The Match Server Manager Writes To The Last Directory In Its Stack
            "-mod", "base;game;KONGOR/configuration;KONGOR/updates;KONGOR/extensions;server-manager",

            // A Trailing Separator Would Escape The Closing Quote
            "-config", '"' + Path.TrimEndingDirectorySeparator(artefactsDirectory) + '"',
            "-execute", '"' + execute + '"',
            "-masterserver", masterServerHostAndPort,

            // The Match Server Manager Passes The Ascension Server Address On To Its Match Servers, Which Make A Call There For Each New Match; This Address Needs To Be Routed To The Project KONGOR Master Server To Avoid A Time Out At Match Start Time, Since The Call Would Otherwise Be Made To A Dead Host
            "-ascensionserver", masterServerHostAndPort,

            // The Addresses Themselves Carry No Scheme; This Switch Makes Every Request To Them Go Over HTTPS, And The Match Server Manager Passes It On To Its Match Servers
            .. useHTTPS ? ["-https"] : Array.Empty<string>(),

            // The Match Server Manager Takes Back Those Of These Processes That Are Its Match Servers, So Their Matches Play On; Without Any, The Switch Is Left Out
            .. survivors.Count is 0 ? Array.Empty<string>() : ["-survivors", string.Join(',', survivors)],

            // Opens The Match Server Manager's Local Control Socket, Which Lets An Operator Reach The Console
            "-controlplane"
        ];
    }
}
