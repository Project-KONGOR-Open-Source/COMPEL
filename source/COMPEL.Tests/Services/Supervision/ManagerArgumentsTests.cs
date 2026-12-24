namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Verifies the command line built for the match server manager: the flag set the legacy COMPEL relied on, the new re-authentication frequency, the upper-casing of the server location, the quoting the "-execute" payload requires to survive on both platforms, the surviving match servers passed on, and the switch that turns HTTPS on.
/// </summary>
public sealed class ManagerArgumentsTests
{
    private static MatchServerManagerOptions SampleOptions() => new ()
    {
        UserName             = "KONGOR",
        Password             = "secret",
        Instances            = 2,
        WarmInstancesTarget  = 2,
        Gateway              = "kongor.net",
        Location             = "EU",
        ServerNamePrefix     = "KONGOR ARENA",
        UseProxy             = true,
        PortRangeOffset      = 0,
        RuntimeArtefactsPath = "DEFAULT",
        Processors           = [0, 1]
    };

    private static string ArtefactsDirectory => Path.Combine(Path.GetTempPath(), OperatingSystem.IsWindows() ? "HON" : ".HON");

    private static string[] Build(params int[] survivors)
    {
        MatchServerManagerOptions options = SampleOptions();

        return ManagerArguments.Build(options, new PortPlan(options), "1.2.3.4", "api.kongor.net", false, ArtefactsDirectory, survivors);
    }

    // Every Argument Of A Master Server Reached Over Plain HTTP, Written Out In Full So That None Can Change Unnoticed
    private static string[] PlainHTTPArguments(string hostAndPort) =>
    [
        "-manager",
        "-noconfig",
        "-mod", "base;game;KONGOR/configuration;KONGOR/updates;KONGOR/extensions;server-manager",
        "-config", '"' + ArtefactsDirectory + '"',
        "-execute", '"' + string.Join(';',
            "Set man_port 1135",
            @"Set man_masterLogin KONGOR\:",
            "Set man_masterPassword secret",
            "Set man_numSlaveAccounts 2",
            "Set man_startServerPort 11235",
            "Set man_endServerPort 11236",
            "Set man_voiceProxyStartPort 11435",
            "Set man_voiceProxyEndPort 11436",
            "Set man_maxServers 2",
            "Set man_idleTarget 2",
            "Set man_enableProxy true",
            "Set man_broadcastSlaves true",
            "Set man_autoServersPerCPU 1",
            @"Set man_allowCPUs 0\,1",
            "Set man_reauthFrequency 30000",
            "Set man_uploadToS3OnDemand 1",
            "Set man_uploadToCDNOnDemand 0",
            @"Set svr_name KONGOR\ ARENA",
            "Set svr_location EU",
            @"Set svr_ip 1\.2\.3\.4",
            @"Set host_affinity \-1",
            "Set upd_checkForUpdates false",
            "Set svr_port 21234") + '"',
        "-masterserver", hostAndPort,
        "-ascensionserver", hostAndPort,
        "-controlplane"
    ];

    private static string[] BuildFor(string masterServer, params int[] survivors)
    {
        MatchServerManagerOptions options = SampleOptions();
        options.MasterServer = masterServer;

        AddressResolver resolver = new (Options.Create(options), NullLogger<AddressResolver>.Instance);

        return ManagerArguments.Build(options, new PortPlan(options), "1.2.3.4", resolver.MasterServerHostAndPort, resolver.MasterServerUsesHTTPS, ArtefactsDirectory, survivors);
    }

    [Test]
    [Arguments("api.kongor.net", "api.kongor.net")]
    [Arguments("localhost:5555", "localhost:5555")]
    [Arguments("192.168.0.10:5555", "192.168.0.10:5555")]
    [Arguments("http://localhost:5555", "localhost:5555")]
    public async Task A_Master_Server_Without_HTTPS_Gives_Exactly_The_Plain_HTTP_Arguments(string masterServer, string hostAndPort)
    {
        string[] arguments = BuildFor(masterServer);

        await Assert.That(string.Join('\n', arguments)).IsEqualTo(string.Join('\n', PlainHTTPArguments(hostAndPort)));
    }

    [Test]
    [Arguments("https://api.kongor.net", "api.kongor.net")]
    [Arguments("HTTPS://host:5558", "host:5558")]
    public async Task A_Master_Server_With_HTTPS_Adds_Only_The_HTTPS_Switch(string masterServer, string hostAndPort)
    {
        string[] arguments = BuildFor(masterServer);
        string[] expected = [.. PlainHTTPArguments(hostAndPort)[..^1], "-https", "-controlplane"];

        await Assert.That(string.Join('\n', arguments)).IsEqualTo(string.Join('\n', expected));
    }

    [Test]
    [Arguments("api.kongor.net")]
    [Arguments("http://localhost:5555")]
    [Arguments("https://api.kongor.net")]
    [Arguments("HTTPS://host:5558")]
    public async Task No_Argument_Holds_A_Scheme(string masterServer)
    {
        await Assert.That(BuildFor(masterServer).Where(argument => argument.Contains("://"))).IsEmpty();
    }

    [Test]
    public async Task The_Argument_Vector_Starts_With_The_Match_Server_Manager_And_Master_Server_Flags()
    {
        string[] arguments = Build();

        using (Assert.Multiple())
        {
            await Assert.That(arguments[0]).IsEqualTo("-manager");
            await Assert.That(arguments.Contains("-noconfig")).IsTrue();
            await Assert.That(arguments.Contains("-masterserver")).IsTrue();
            await Assert.That(arguments.Contains("api.kongor.net")).IsTrue();
        }
    }

    [Test]
    public async Task The_Ascension_Server_Is_The_Master_Server()
    {
        string[] arguments = Build();

        int ascensionIndex = Array.IndexOf(arguments, "-ascensionserver");

        using (Assert.Multiple())
        {
            await Assert.That(ascensionIndex).IsGreaterThanOrEqualTo(0);
            await Assert.That(arguments[ascensionIndex + 1]).IsEqualTo("api.kongor.net");
        }
    }

    [Test]
    public async Task The_Argument_Vector_Carries_The_Mod_Stack()
    {
        string[] arguments = Build();

        int modIndex = Array.IndexOf(arguments, "-mod");

        using (Assert.Multiple())
        {
            await Assert.That(modIndex).IsGreaterThanOrEqualTo(0);
            await Assert.That(arguments[modIndex + 1]).IsEqualTo("base;game;KONGOR/configuration;KONGOR/updates;KONGOR/extensions;server-manager");
        }
    }

    [Test]
    public async Task The_Execute_Payload_Carries_The_Legacy_Flags_And_The_New_Reauthentication_Frequency()
    {
        string joined = string.Join(' ', Build());

        using (Assert.Multiple())
        {
            // The Master Login Carries A Trailing Colon So The Match Server Manager Can Append A Per-Instance Index
            await Assert.That(joined.Contains(@"Set man_masterLogin KONGOR\:")).IsTrue();
            await Assert.That(joined.Contains("Set man_startServerPort 11235")).IsTrue();
            await Assert.That(joined.Contains("Set man_endServerPort 11236")).IsTrue();
            await Assert.That(joined.Contains("Set man_enableProxy true")).IsTrue();
            await Assert.That(joined.Contains("Set man_reauthFrequency 30000")).IsTrue();
            await Assert.That(joined.Contains("Set man_idleTarget 2")).IsTrue();
            await Assert.That(joined.Contains(@"Set host_affinity \-1")).IsTrue();
            await Assert.That(joined.Contains("Set svr_location EU")).IsTrue();
            await Assert.That(joined.Contains(@"Set svr_ip 1\.2\.3\.4")).IsTrue();
        }
    }

    [Test]
    public async Task The_Location_Is_Upper_Cased_In_The_Execute_Payload()
    {
        MatchServerManagerOptions options = SampleOptions();
        options.Location = "eu";

        string joined = string.Join(' ', ManagerArguments.Build(options, new PortPlan(options), "1.2.3.4", "api.kongor.net", false, ArtefactsDirectory, []));

        await Assert.That(joined.Contains("Set svr_location EU")).IsTrue();
    }

    [Test]
    public async Task The_Execute_Payload_Is_A_Single_Argument_Wrapped_In_Literal_Quotes()
    {
        string[] arguments = Build();

        int executeIndex = Array.IndexOf(arguments, "-execute");
        string payload = arguments[executeIndex + 1];

        using (Assert.Multiple())
        {
            await Assert.That(executeIndex).IsGreaterThanOrEqualTo(0);
            await Assert.That(payload.StartsWith('"')).IsTrue();
            await Assert.That(payload.EndsWith('"')).IsTrue();
        }
    }

    [Test]
    public async Task The_Server_Name_Is_Passed_As_Written()
    {
        MatchServerManagerOptions options = SampleOptions();
        options.ServerNamePrefix = "My Server Name";

        string joined = string.Join(' ', ManagerArguments.Build(options, new PortPlan(options), "1.2.3.4", "api.kongor.net", false, ArtefactsDirectory, []));

        using (Assert.Multiple())
        {
            await Assert.That(joined.Contains(@"Set svr_name My\ Server\ Name;")).IsTrue();
            await Assert.That(joined.Contains(@"Name\ 0")).IsFalse();
        }
    }

    [Test]
    public async Task A_Value_Ending_In_A_Backslash_Keeps_The_Closing_Quote()
    {
        MatchServerManagerOptions options = SampleOptions();
        options.Password = @"abc\";

        string[] arguments = ManagerArguments.Build(options, new PortPlan(options), "1.2.3.4", "api.kongor.net", false, ArtefactsDirectory, []);
        string payload = arguments[Array.IndexOf(arguments, "-execute") + 1];

        using (Assert.Multiple())
        {
            await Assert.That(payload.Contains(@"Set man_masterPassword abc\\;")).IsTrue();
            await Assert.That(payload.EndsWith('"')).IsTrue();
        }
    }

    [Test]
    public async Task The_Match_Server_Manager_Port_Comes_From_The_Port_Plan()
    {
        string joined = string.Join(' ', Build());

        await Assert.That(joined.Contains("Set man_port 1135")).IsTrue();
    }

    [Test]
    [Arguments(new byte[] { 0x0F }, "0,1,2,3")]
    [Arguments(new byte[] { 0xF0 }, "4,5,6,7")]
    [Arguments(new byte[] { 0x0B, 0x81 }, "0,1,3,8,15")]
    [Arguments(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0x80, 0x01, 0, 0, 0, 0, 0, 0, 0x80 }, "63,64,127")]
    [Arguments(new byte[] { 0, 0 }, "")]
    public async Task The_Allowed_Processors_Are_The_Set_Bits_Of_The_Affinity_Mask_In_Order(byte[] affinityMask, string processors)
    {
        await Assert.That(string.Join(',', ManagerArguments.AllowedProcessors(affinityMask))).IsEqualTo(processors);
    }

    [Test]
    [ExcludeOn(OS.Windows)]
    [SupportedOSPlatform("linux")]
    public async Task The_Kernels_Answer_Agrees_With_The_Process_Affinity_Below_The_65th_Processor()
    {
        using Process process = Process.GetCurrentProcess();

        IReadOnlyList<int> fromProcess = ManagerArguments.AllowedProcessors(BitConverter.GetBytes((long) process.ProcessorAffinity));
        IReadOnlyList<int> fromKernel = ManagerArguments.AllowedProcessorsOnLinux();

        await Assert.That(string.Join(',', fromKernel.Where(processor => processor < 64))).IsEqualTo(string.Join(',', fromProcess));
    }

    [Test]
    public async Task Match_Servers_Start_Only_On_The_Allowed_Processors()
    {
        MatchServerManagerOptions options = SampleOptions();
        options.Processors = ManagerArguments.AllowedProcessors([0xF0]);

        string joined = string.Join(' ', ManagerArguments.Build(options, new PortPlan(options), "1.2.3.4", "api.kongor.net", false, ArtefactsDirectory, []));

        using (Assert.Multiple())
        {
            await Assert.That(joined.Contains(@"Set man_allowCPUs 4\,5\,6\,7;")).IsTrue();
            await Assert.That(joined.Contains("Set man_maxServers 4;")).IsTrue();
        }
    }

    [Test]
    public async Task The_User_Directory_Is_Passed_With_Config()
    {
        string[] arguments = Build();

        int configIndex = Array.IndexOf(arguments, "-config");

        using (Assert.Multiple())
        {
            await Assert.That(configIndex).IsGreaterThanOrEqualTo(0);
            await Assert.That(arguments[configIndex + 1]).IsEqualTo('"' + ArtefactsDirectory + '"');
        }
    }

    [Test]
    public async Task A_Runtime_Artefacts_Path_With_A_Space_Is_Quoted()
    {
        string runtime = OperatingSystem.IsWindows() ? @"C:\HoN Runtime" : "/srv/hon runtime";
        string expected = Path.Combine(runtime, OperatingSystem.IsWindows() ? "HON" : ".HON");

        MatchServerManagerOptions options = SampleOptions();
        options.RuntimeArtefactsPath = runtime;

        string directory = new ArtefactsLocator(Options.Create(options)).ArtefactsDirectory;
        string[] arguments = ManagerArguments.Build(options, new PortPlan(options), "1.2.3.4", "api.kongor.net", false, directory, []);

        await Assert.That(arguments[Array.IndexOf(arguments, "-config") + 1]).IsEqualTo('"' + expected + '"');
    }

    [Test]
    public async Task A_Trailing_Separator_Is_Trimmed_So_The_Closing_Quote_Is_Not_Escaped()
    {
        MatchServerManagerOptions options = SampleOptions();

        string[] arguments = ManagerArguments.Build(options, new PortPlan(options), "1.2.3.4", "api.kongor.net", false, ArtefactsDirectory + Path.DirectorySeparatorChar, []);

        await Assert.That(arguments[Array.IndexOf(arguments, "-config") + 1]).IsEqualTo('"' + ArtefactsDirectory + '"');
    }

    [Test]
    public async Task The_Directory_Arguments_Come_Before_Execute()
    {
        string[] arguments = Build(101, 202);

        string[] flags = arguments.Where(argument => argument.StartsWith('-')).ToArray();

        await Assert.That(string.Join(' ', flags)).IsEqualTo("-manager -noconfig -mod -config -execute -masterserver -ascensionserver -survivors -controlplane");
    }

    [Test]
    public async Task The_HTTPS_Switch_Follows_The_Addresses()
    {
        string[] flags = BuildFor("https://api.kongor.net", 101, 202).Where(argument => argument.StartsWith('-')).ToArray();

        await Assert.That(string.Join(' ', flags)).IsEqualTo("-manager -noconfig -mod -config -execute -masterserver -ascensionserver -https -survivors -controlplane");
    }

    [Test]
    public async Task The_Control_Plane_Is_Always_Passed_Last()
    {
        string[] arguments = Build();

        await Assert.That(arguments[^1]).IsEqualTo("-controlplane");
    }

    [Test]
    public async Task The_Survivors_Are_Passed_Before_The_Control_Plane()
    {
        string[] arguments = Build(101, 202);

        using (Assert.Multiple())
        {
            await Assert.That(arguments[^3]).IsEqualTo("-survivors");
            await Assert.That(arguments[^1]).IsEqualTo("-controlplane");
        }
    }

    [Test]
    public async Task No_Survivors_Pass_No_Switch()
    {
        string[] arguments = Build();

        await Assert.That(arguments.Contains("-survivors")).IsFalse();
    }

    [Test]
    public async Task The_Survivors_Are_Joined_With_Commas()
    {
        string[] arguments = Build(101, 202, 303);

        await Assert.That(arguments[Array.IndexOf(arguments, "-survivors") + 1]).IsEqualTo("101,202,303");
    }
}
