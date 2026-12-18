namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Verifies the command line built for the match server manager: the flag set the legacy COMPEL relied on, the new re-authentication frequency, the upper-casing of the server location, the quoting the "-execute" payload requires to survive on both platforms, and the surviving match servers passed on.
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

        return ManagerArguments.Build(options, new PortPlan(options), "1.2.3.4", "api.kongor.net", ArtefactsDirectory, survivors);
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

        string joined = string.Join(' ', ManagerArguments.Build(options, new PortPlan(options), "1.2.3.4", "api.kongor.net", ArtefactsDirectory, []));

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

        string joined = string.Join(' ', ManagerArguments.Build(options, new PortPlan(options), "1.2.3.4", "api.kongor.net", ArtefactsDirectory, []));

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

        string[] arguments = ManagerArguments.Build(options, new PortPlan(options), "1.2.3.4", "api.kongor.net", ArtefactsDirectory, []);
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
    [Arguments(0xF0L, "4,5,6,7")]
    [Arguments(0b1011L, "0,1,3")]
    [Arguments(long.MinValue, "63")]
    [Arguments(0L, "")]
    public async Task The_Allowed_Processors_Are_The_Set_Bits_Of_The_Affinity_Mask_In_Order(long affinityMask, string processors)
    {
        await Assert.That(string.Join(',', ManagerArguments.AllowedProcessors(affinityMask))).IsEqualTo(processors);
    }

    // The Kernel Separates The List From Its Name With A Tab, Which The Last Case Keeps
    [Test]
    [Arguments("0-3", "0,1,2,3")]
    [Arguments("5", "5")]
    [Arguments("0-1,4,6-7", "0,1,4,6,7")]
    [Arguments("62-65,127", "62,63,64,65,127")]
    [Arguments("\t0-2,8", "0,1,2,8")]
    public async Task The_Allowed_Processors_Are_Those_Of_The_Kernels_List_In_Order(string processorList, string processors)
    {
        await Assert.That(string.Join(',', ManagerArguments.AllowedProcessors(processorList))).IsEqualTo(processors);
    }

    [Test]
    [ExcludeOn(OS.Windows)]
    [SupportedOSPlatform("linux")]
    public async Task The_Kernels_List_Agrees_With_The_Affinity_Mask_Below_The_65th_Processor()
    {
        using Process process = Process.GetCurrentProcess();

        IReadOnlyList<int> fromMask = ManagerArguments.AllowedProcessors(process.ProcessorAffinity);
        IReadOnlyList<int> fromList = ManagerArguments.AllowedProcessorsOnLinux();

        await Assert.That(string.Join(',', fromList.Where(processor => processor < 64))).IsEqualTo(string.Join(',', fromMask));
    }

    [Test]
    public async Task Match_Servers_Start_Only_On_The_Allowed_Processors()
    {
        MatchServerManagerOptions options = SampleOptions();
        options.Processors = ManagerArguments.AllowedProcessors(0xF0);

        string joined = string.Join(' ', ManagerArguments.Build(options, new PortPlan(options), "1.2.3.4", "api.kongor.net", ArtefactsDirectory, []));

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
        string[] arguments = ManagerArguments.Build(options, new PortPlan(options), "1.2.3.4", "api.kongor.net", directory, []);

        await Assert.That(arguments[Array.IndexOf(arguments, "-config") + 1]).IsEqualTo('"' + expected + '"');
    }

    [Test]
    public async Task A_Trailing_Separator_Is_Trimmed_So_The_Closing_Quote_Is_Not_Escaped()
    {
        MatchServerManagerOptions options = SampleOptions();

        string[] arguments = ManagerArguments.Build(options, new PortPlan(options), "1.2.3.4", "api.kongor.net", ArtefactsDirectory + Path.DirectorySeparatorChar, []);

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
