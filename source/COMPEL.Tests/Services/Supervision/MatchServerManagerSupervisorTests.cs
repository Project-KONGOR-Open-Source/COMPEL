namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Verifies the parts of the supervisor that need no match server manager: when the supervision ends, what the end sweeps, which processes are passed on to a new match server manager, when a synchronisation begins, and whether the match server manager is started with HTTPS.
/// </summary>
public sealed class MatchServerManagerSupervisorTests
{
    [Test]
    public async Task Supervision_Ends_As_Soon_As_The_Application_Starts_Stopping()
    {
        RecordingInstallationProcesses installationProcesses = new ();
        StoppableLifetime applicationLifetime = new ();

        using MatchServerManagerSupervisor supervisor = Supervisor(installationProcesses, applicationLifetime);

        // The Distribution Is Never Ready And The Host's Stopping Token Is Never Cancelled Here, So Only The Application's Stop Can End The Supervision
        await supervisor.StartAsync(CancellationToken.None);

        applicationLifetime.StopApplication();

        Task supervision = supervisor.ExecuteTask ?? throw new InvalidOperationException("The Supervision Did Not Start");

        using (Assert.Multiple())
        {
            await Assert.That(async () => await supervision.WaitAsync(TimeSpan.FromSeconds(10))).ThrowsNothing();
            await Assert.That(installationProcesses.ListCount).IsEqualTo(0);
        }
    }

    [Test]
    public async Task Ending_Everything_Without_A_Manager_Still_Sweeps()
    {
        RecordingInstallationProcesses installationProcesses = new ();

        using MatchServerManagerSupervisor supervisor = Supervisor(installationProcesses, new StoppableLifetime());

        await supervisor.EndEverything();

        await Assert.That(installationProcesses.SweepCount).IsEqualTo(1);
    }

    [Test]
    public async Task The_Manager_Being_Replaced_Is_Not_Passed_On()
    {
        IReadOnlyList<int> survivors = MatchServerManagerSupervisor.Survivors([101, 202, 303], 202);

        await Assert.That(string.Join(",", survivors)).IsEqualTo("101,303");
    }

    [Test]
    public async Task Without_A_Manager_Left_Running_Every_Process_Is_Passed_On()
    {
        IReadOnlyList<int> survivors = MatchServerManagerSupervisor.Survivors([101, 202], null);

        await Assert.That(string.Join(",", survivors)).IsEqualTo("101,202");
    }

    [Test]
    public async Task A_Refused_Synchronisation_Raises_No_Flag()
    {
        FixedInstallationProcesses installationProcesses = new (4242);
        DistributionSynchronisationService distribution = Distribution(installationProcesses);

        using MatchServerManagerSupervisor supervisor = Supervisor(installationProcesses, new StoppableLifetime(), distribution);

        // The Match Server Manager Is Stopped, But A Match Server It Left Still Runs
        supervisor.RequestStop();

        bool begun = await supervisor.BeginSynchronisation(() => ManagementInterfaceEndpoints.RefusesSynchronisation(supervisor.IsRunning, supervisor.DesiredRunning, installationProcesses), CancellationToken.None);

        using (Assert.Multiple())
        {
            await Assert.That(begun).IsFalse();
            await Assert.That(distribution.IsSynchronising).IsFalse();
        }
    }

    [Test]
    public async Task A_Synchronisation_Is_Refused_While_The_Manager_Is_Wanted()
    {
        FixedInstallationProcesses installationProcesses = new ();
        DistributionSynchronisationService distribution = Distribution(installationProcesses);

        using MatchServerManagerSupervisor supervisor = Supervisor(installationProcesses, new StoppableLifetime(), distribution);

        bool begun = await supervisor.BeginSynchronisation(() => ManagementInterfaceEndpoints.RefusesSynchronisation(supervisor.IsRunning, supervisor.DesiredRunning, installationProcesses), CancellationToken.None);

        using (Assert.Multiple())
        {
            await Assert.That(begun).IsFalse();
            await Assert.That(distribution.IsSynchronising).IsFalse();
        }
    }

    // A Test Build Is A Development Build, So The Synchronisation Begun Here Ends At Once Without Touching Anything
    [Test]
    public async Task A_Synchronisation_Begins_When_Nothing_Runs_Or_Is_Wanted()
    {
        FixedInstallationProcesses installationProcesses = new ();

        using MatchServerManagerSupervisor supervisor = Supervisor(installationProcesses, new StoppableLifetime(), Distribution(installationProcesses));

        supervisor.RequestStop();

        bool begun = await supervisor.BeginSynchronisation(() => ManagementInterfaceEndpoints.RefusesSynchronisation(supervisor.IsRunning, supervisor.DesiredRunning, installationProcesses), CancellationToken.None);

        await Assert.That(begun).IsTrue();
    }

    [Test]
    public async Task A_Launch_After_A_Previous_Manager_Keeps_The_Existing_Console_Log()
    {
        string runtimeDirectory = Path.Combine(Path.GetTempPath(), "COMPEL-SupervisorTests-" + Guid.NewGuid().ToString("N"));
        FixedInstallationProcesses installationProcesses = new ();

        try
        {
            // No Process Has This Number And Start Time, So The Previous Manager Has Already Gone
            using MatchServerManagerSupervisor supervisor = Supervisor(installationProcesses, new StoppableLifetime(), Distribution(installationProcesses), runtimeDirectory, new PreviousManager(int.MaxValue, 1));

            string managerDirectory = Path.Combine(runtimeDirectory, OperatingSystem.IsWindows() ? "HON" : ".HON", "server-manager");
            Directory.CreateDirectory(managerDirectory);
            File.WriteAllText(Path.Combine(managerDirectory, "console.log"), "old manager lines");

            supervisor.EndPreviousManager();

            using (Assert.Multiple())
            {
                await Assert.That(File.Exists(Path.Combine(managerDirectory, "console.log"))).IsFalse();
                await Assert.That(Directory.GetFiles(managerDirectory, "console-crashed-*.log").Length).IsEqualTo(1);
            }
        }

        finally { RemoveDirectory(runtimeDirectory); }
    }

    [Test]
    public async Task A_Launch_After_A_Previous_Manager_Keeps_The_Existing_Error_Stream_File()
    {
        string runtimeDirectory = Path.Combine(Path.GetTempPath(), "COMPEL-SupervisorTests-" + Guid.NewGuid().ToString("N"));
        FixedInstallationProcesses installationProcesses = new ();

        try
        {
            // No Process Has This Number And Start Time, So The Previous Manager Has Already Gone
            using MatchServerManagerSupervisor supervisor = Supervisor(installationProcesses, new StoppableLifetime(), Distribution(installationProcesses), runtimeDirectory, new PreviousManager(int.MaxValue, 1));

            string managerDirectory = Path.Combine(runtimeDirectory, OperatingSystem.IsWindows() ? "HON" : ".HON", "server-manager");
            Directory.CreateDirectory(managerDirectory);
            File.WriteAllText(Path.Combine(managerDirectory, "error-stream.log"), "old manager lines");

            supervisor.EndPreviousManager();

            string[] kept = Directory.GetFiles(managerDirectory, "error-stream-crashed-*.log");

            using (Assert.Multiple())
            {
                await Assert.That(kept.Length).IsEqualTo(1);
                await Assert.That(kept.Select(File.ReadAllText)).Contains("old manager lines");
            }
        }

        finally { RemoveDirectory(runtimeDirectory); }
    }

    [Test]
    public async Task A_Launch_After_A_Previous_Manager_Copies_Its_Error_Stream_File_Again_Just_Before_The_New_Manager_Starts()
    {
        string runtimeDirectory = Path.Combine(Path.GetTempPath(), "COMPEL-SupervisorTests-" + Guid.NewGuid().ToString("N"));
        string installationDirectory = Path.Combine(runtimeDirectory, "installation");
        FixedInstallationProcesses installationProcesses = new ();

        try
        {
            // No Process Has This Number And Start Time, So The Previous Manager Has Already Gone
            using MatchServerManagerSupervisor supervisor = Supervisor(installationProcesses, new StoppableLifetime(), Distribution(installationProcesses, installationDirectory), runtimeDirectory, new PreviousManager(int.MaxValue, 1));

            string managerDirectory = Path.Combine(runtimeDirectory, OperatingSystem.IsWindows() ? "HON" : ".HON", "server-manager");
            string errorStreamPath = Path.Combine(managerDirectory, "error-stream.log");
            Directory.CreateDirectory(managerDirectory);
            File.WriteAllText(errorStreamPath, "old manager lines");

            supervisor.EndPreviousManager();

            // A Surviving Match Server Writes On Until The New Manager Empties The File At Its Start
            File.AppendAllText(errorStreamPath, " survivor lines");

            await Assert.That(() => LaunchUnstartable(supervisor, installationDirectory)).Throws<Win32Exception>();

            string[] kept = Directory.GetFiles(managerDirectory, "error-stream-crashed-*.log");

            using (Assert.Multiple())
            {
                await Assert.That(kept.Length).IsEqualTo(1);
                await Assert.That(kept.Select(File.ReadAllText)).Contains("old manager lines survivor lines");
            }
        }

        finally { RemoveDirectory(runtimeDirectory); }
    }

    [Test]
    public async Task A_Crashed_Managers_Error_Stream_File_Is_Copied_Again_Just_Before_The_Next_Manager_Starts()
    {
        string runtimeDirectory = Path.Combine(Path.GetTempPath(), "COMPEL-SupervisorTests-" + Guid.NewGuid().ToString("N"));
        string installationDirectory = Path.Combine(runtimeDirectory, "installation");
        FixedInstallationProcesses installationProcesses = new ();

        try
        {
            using MatchServerManagerSupervisor supervisor = Supervisor(installationProcesses, new StoppableLifetime(), Distribution(installationProcesses, installationDirectory), runtimeDirectory, null);

            string managerDirectory = Path.Combine(runtimeDirectory, OperatingSystem.IsWindows() ? "HON" : ".HON", "server-manager");
            string errorStreamPath = Path.Combine(managerDirectory, "error-stream.log");
            Directory.CreateDirectory(managerDirectory);
            File.WriteAllText(errorStreamPath, "crashed manager lines");

            // The Match Server Manager's Unexpected Exit, Seen Before The Backoff Delays The Next Launch
            supervisor.OnProcessExited(null, EventArgs.Empty);

            File.AppendAllText(errorStreamPath, " survivor lines");

            await Assert.That(() => LaunchUnstartable(supervisor, installationDirectory)).Throws<Win32Exception>();

            string[] kept = Directory.GetFiles(managerDirectory, "error-stream-crashed-*.log");

            using (Assert.Multiple())
            {
                await Assert.That(kept.Length).IsEqualTo(1);
                await Assert.That(kept.Select(File.ReadAllText)).Contains("crashed manager lines survivor lines");
            }
        }

        finally { RemoveDirectory(runtimeDirectory); }
    }

    [Test]
    public async Task An_Exit_Code_Of_0_Keeps_The_Files_Under_The_Ended_Name()
    {
        string runtimeDirectory = Path.Combine(Path.GetTempPath(), "COMPEL-SupervisorTests-" + Guid.NewGuid().ToString("N"));
        string installationDirectory = Path.Combine(runtimeDirectory, "installation");
        FixedInstallationProcesses installationProcesses = new ();
        RecordingLogger<MatchServerManagerSupervisor> logger = new ();

        try
        {
            using MatchServerManagerSupervisor supervisor = Supervisor(installationProcesses, new StoppableLifetime(), Distribution(installationProcesses, installationDirectory), runtimeDirectory, null, logger);

            string managerDirectory = Path.Combine(runtimeDirectory, OperatingSystem.IsWindows() ? "HON" : ".HON", "server-manager");
            string errorStreamPath = Path.Combine(managerDirectory, "error-stream.log");
            Directory.CreateDirectory(managerDirectory);
            File.WriteAllText(Path.Combine(managerDirectory, "console.log"), "manager lines");
            File.WriteAllText(errorStreamPath, "manager lines");

            supervisor.OnManagerExited(0);

            File.AppendAllText(errorStreamPath, " survivor lines");

            await Assert.That(() => LaunchUnstartable(supervisor, installationDirectory)).Throws<Win32Exception>();

            using (Assert.Multiple())
            {
                await Assert.That(File.Exists(Path.Combine(managerDirectory, "console.log"))).IsFalse();
                await Assert.That(Directory.GetFiles(managerDirectory, "console-ended-*.log").Select(File.ReadAllText)).Contains("manager lines");
                await Assert.That(Directory.GetFiles(managerDirectory, "error-stream-ended-*.log").Select(File.ReadAllText)).Contains("manager lines survivor lines");
                await Assert.That(Directory.GetFiles(managerDirectory, "*-crashed-*.log")).IsEmpty();
                await Assert.That(logger.Lines).Contains((Microsoft.Extensions.Logging.LogLevel.Information, "The Match Server Manager Exited With Code 0 And Is Launched Again"));
                await Assert.That(logger.Lines.Any(line => line.Message.Contains("Crashed"))).IsFalse();
            }
        }

        finally { RemoveDirectory(runtimeDirectory); }
    }

    [Test]
    public async Task Any_Other_Exit_Code_Keeps_The_Files_Under_The_Crashed_Name()
    {
        string runtimeDirectory = Path.Combine(Path.GetTempPath(), "COMPEL-SupervisorTests-" + Guid.NewGuid().ToString("N"));
        FixedInstallationProcesses installationProcesses = new ();
        RecordingLogger<MatchServerManagerSupervisor> logger = new ();

        try
        {
            using MatchServerManagerSupervisor supervisor = Supervisor(installationProcesses, new StoppableLifetime(), Distribution(installationProcesses), runtimeDirectory, null, logger);

            string managerDirectory = Path.Combine(runtimeDirectory, OperatingSystem.IsWindows() ? "HON" : ".HON", "server-manager");
            Directory.CreateDirectory(managerDirectory);
            File.WriteAllText(Path.Combine(managerDirectory, "console.log"), "manager lines");
            File.WriteAllText(Path.Combine(managerDirectory, "error-stream.log"), "manager lines");

            supervisor.OnManagerExited(3);

            using (Assert.Multiple())
            {
                await Assert.That(Directory.GetFiles(managerDirectory, "console-crashed-*.log").Length).IsEqualTo(1);
                await Assert.That(Directory.GetFiles(managerDirectory, "error-stream-crashed-*.log").Length).IsEqualTo(1);
                await Assert.That(Directory.GetFiles(managerDirectory, "*-ended-*.log")).IsEmpty();
                await Assert.That(logger.Lines).Contains((Microsoft.Extensions.Logging.LogLevel.Warning, "The Match Server Manager Exited With Code 3"));
                await Assert.That(logger.Lines.Any(line => line.Message.StartsWith("Kept The Crashed Match Server Manager's console.log As console-crashed-"))).IsTrue();
            }
        }

        finally { RemoveDirectory(runtimeDirectory); }
    }

    [Test]
    public async Task A_Launch_That_Fails_To_Start_The_Manager_Leaves_The_Error_Stream_File_To_Be_Copied_Again_At_The_Next_Launch()
    {
        string runtimeDirectory = Path.Combine(Path.GetTempPath(), "COMPEL-SupervisorTests-" + Guid.NewGuid().ToString("N"));
        string installationDirectory = Path.Combine(runtimeDirectory, "installation");
        FixedInstallationProcesses installationProcesses = new ();

        try
        {
            using MatchServerManagerSupervisor supervisor = Supervisor(installationProcesses, new StoppableLifetime(), Distribution(installationProcesses, installationDirectory), runtimeDirectory, null);

            string managerDirectory = Path.Combine(runtimeDirectory, OperatingSystem.IsWindows() ? "HON" : ".HON", "server-manager");
            string errorStreamPath = Path.Combine(managerDirectory, "error-stream.log");
            Directory.CreateDirectory(managerDirectory);
            File.WriteAllText(errorStreamPath, "crashed manager lines");

            supervisor.OnProcessExited(null, EventArgs.Empty);

            File.AppendAllText(errorStreamPath, " survivor lines");

            await Assert.That(() => LaunchUnstartable(supervisor, installationDirectory)).Throws<Win32Exception>();

            // No Manager Started To Empty The File, So The Surviving Match Servers Write On Until The Next Launch
            File.AppendAllText(errorStreamPath, " later survivor lines");

            await Assert.That(() => LaunchUnstartable(supervisor, installationDirectory)).Throws<Win32Exception>();

            string[] kept = Directory.GetFiles(managerDirectory, "error-stream-crashed-*.log");

            using (Assert.Multiple())
            {
                await Assert.That(kept.Length).IsEqualTo(1);
                await Assert.That(kept.Select(File.ReadAllText)).Contains("crashed manager lines survivor lines later survivor lines");
            }
        }

        finally { RemoveDirectory(runtimeDirectory); }
    }

    [Test]
    [ExcludeOn(OS.Windows)]
    [UnsupportedOSPlatform("windows")]
    public async Task A_Launch_That_Starts_The_Manager_Leaves_Nothing_To_Copy_Again_At_The_Next_Launch()
    {
        string runtimeDirectory = Path.Combine(Path.GetTempPath(), "COMPEL-SupervisorTests-" + Guid.NewGuid().ToString("N"));
        string installationDirectory = Path.Combine(runtimeDirectory, "installation");
        RecordingInstallationProcesses installationProcesses = new ();

        try
        {
            using MatchServerManagerSupervisor supervisor = Supervisor(installationProcesses, new StoppableLifetime(), Distribution(installationProcesses, installationDirectory), runtimeDirectory, null);

            string managerDirectory = Path.Combine(runtimeDirectory, ".HON", "server-manager");
            string errorStreamPath = Path.Combine(managerDirectory, "error-stream.log");
            Directory.CreateDirectory(managerDirectory);
            File.WriteAllText(errorStreamPath, "crashed manager lines");

            supervisor.OnProcessExited(null, EventArgs.Empty);

            // A Stand-In For The Manager, Which Runs Until It Is Ended
            Directory.CreateDirectory(installationDirectory);
            StandInPrograms.Write(Path.Combine(installationDirectory, HeroesOfNewerthExecutable.FileName), "#!/bin/sh\nexec sleep infinity\n");

            supervisor.ServerAddress = "127.0.0.1";

            try { supervisor.LaunchProcess(CancellationToken.None); }
            finally { await supervisor.EndEverything(); }

            // The New Manager Emptied The File At Its Start And Wrote Its Own Lines, Which Belong To No Crashed Manager
            File.WriteAllText(errorStreamPath, "new manager lines");

            await Assert.That(() => LaunchUnstartable(supervisor, installationDirectory)).Throws<Win32Exception>();

            string[] kept = Directory.GetFiles(managerDirectory, "error-stream-crashed-*.log");

            using (Assert.Multiple())
            {
                await Assert.That(kept.Length).IsEqualTo(1);
                await Assert.That(kept.Select(File.ReadAllText)).Contains("crashed manager lines");
            }
        }

        finally { RemoveDirectory(runtimeDirectory); }
    }

    [Test]
    [ExcludeOn(OS.Windows)]
    [UnsupportedOSPlatform("windows")]
    [Arguments("localhost:5555", "localhost:5555", "-controlplane")]
    [Arguments("https://localhost:5558", "localhost:5558", "-https -controlplane")]
    public async Task The_Manager_Is_Started_With_HTTPS_Only_When_The_Master_Server_Uses_It(string masterServer, string hostAndPort, string lastArguments)
    {
        string runtimeDirectory = Path.Combine(Path.GetTempPath(), "COMPEL-SupervisorTests-" + Guid.NewGuid().ToString("N"));
        string installationDirectory = Path.Combine(runtimeDirectory, "installation");
        string argumentsPath = Path.Combine(installationDirectory, "arguments");
        RecordingInstallationProcesses installationProcesses = new ();

        try
        {
            using MatchServerManagerSupervisor supervisor = Supervisor(installationProcesses, new StoppableLifetime(), Distribution(installationProcesses, installationDirectory), runtimeDirectory, null, masterServer: masterServer);

            // A Stand-In For The Manager, Which Writes Down Its Arguments And Runs Until It Is Ended; The File Is Renamed Once It Is Complete
            Directory.CreateDirectory(installationDirectory);
            StandInPrograms.Write(Path.Combine(installationDirectory, HeroesOfNewerthExecutable.FileName), "#!/bin/sh\nprintf '%s\\n' \"$@\" > arguments.partial\nmv arguments.partial arguments\nexec sleep infinity\n");

            supervisor.ServerAddress = "127.0.0.1";

            try
            {
                supervisor.LaunchProcess(CancellationToken.None);

                for (int attempt = 0; attempt < 100 && File.Exists(argumentsPath) is false; attempt++)
                    await Task.Delay(TimeSpan.FromMilliseconds(100));
            }

            finally { await supervisor.EndEverything(); }

            await Assert.That(File.ReadAllText(argumentsPath).ReplaceLineEndings(" ")).EndsWith($" -masterserver {hostAndPort} -ascensionserver {hostAndPort} {lastArguments} ");
        }

        finally { RemoveDirectory(runtimeDirectory); }
    }

    [Test]
    public async Task A_Launch_Without_A_Previous_Manager_Keeps_Nothing()
    {
        string runtimeDirectory = Path.Combine(Path.GetTempPath(), "COMPEL-SupervisorTests-" + Guid.NewGuid().ToString("N"));
        string installationDirectory = Path.Combine(runtimeDirectory, "installation");
        FixedInstallationProcesses installationProcesses = new ();

        try
        {
            using MatchServerManagerSupervisor supervisor = Supervisor(installationProcesses, new StoppableLifetime(), Distribution(installationProcesses, installationDirectory), runtimeDirectory, null);

            string managerDirectory = Path.Combine(runtimeDirectory, OperatingSystem.IsWindows() ? "HON" : ".HON", "server-manager");
            Directory.CreateDirectory(managerDirectory);
            File.WriteAllText(Path.Combine(managerDirectory, "console.log"), "lines");
            File.WriteAllText(Path.Combine(managerDirectory, "error-stream.log"), "lines");

            await Assert.That(() => LaunchUnstartable(supervisor, installationDirectory)).Throws<Win32Exception>();

            using (Assert.Multiple())
            {
                await Assert.That(File.Exists(Path.Combine(managerDirectory, "console.log"))).IsTrue();
                await Assert.That(Directory.GetFiles(managerDirectory, "console-crashed-*.log").Length).IsEqualTo(0);
                await Assert.That(Directory.GetFiles(managerDirectory, "error-stream-crashed-*.log").Length).IsEqualTo(0);
            }
        }

        finally { RemoveDirectory(runtimeDirectory); }
    }

    // The Executable Is A File The Operating System Cannot Run, So The Launch Goes As Far As Starting The Manager, Which Throws
    private static void LaunchUnstartable(MatchServerManagerSupervisor supervisor, string installationDirectory)
    {
        Directory.CreateDirectory(installationDirectory);
        File.WriteAllText(Path.Combine(installationDirectory, HeroesOfNewerthExecutable.FileName), "not an executable");

        supervisor.ServerAddress = "127.0.0.1";
        supervisor.LaunchProcess(CancellationToken.None);
    }

    private static void RemoveDirectory(string directory)
    {
        try { Directory.Delete(directory, true); }
        catch (IOException) { }
    }

    private static DistributionSynchronisationService Distribution(IInstallationProcesses installationProcesses)
        => Distribution(installationProcesses, string.Empty);

    private static DistributionSynchronisationService Distribution(IInstallationProcesses installationProcesses, string installationDirectory)
        => new (Options.Create(new CDNOptions { InstallationDirectory = installationDirectory }), installationProcesses, NullLogger<DistributionSynchronisationService>.Instance);

    private static MatchServerManagerSupervisor Supervisor(IInstallationProcesses installationProcesses, IHostApplicationLifetime applicationLifetime)
        => Supervisor(installationProcesses, applicationLifetime, Distribution(installationProcesses));

    private static MatchServerManagerSupervisor Supervisor(IInstallationProcesses installationProcesses, IHostApplicationLifetime applicationLifetime, DistributionSynchronisationService distribution)
        => Supervisor(installationProcesses, applicationLifetime, distribution, "DEFAULT", null);

    private static MatchServerManagerSupervisor Supervisor(IInstallationProcesses installationProcesses, IHostApplicationLifetime applicationLifetime, DistributionSynchronisationService distribution, string runtimeArtefactsPath, PreviousManager? previousManager, ILogger<MatchServerManagerSupervisor>? logger = null, string masterServer = "localhost:5555")
    {
        MatchServerManagerOptions options = new ()
        {
            UserName             = "KONGOR",
            Password             = "secret",
            Instances            = 2,
            WarmInstancesTarget  = 2,
            Gateway              = "kongor.net",
            MasterServer         = masterServer,
            Location             = "EU",
            ServerNamePrefix     = "KONGOR ARENA",
            UseProxy             = false,
            PortRangeOffset      = 0,
            RuntimeArtefactsPath = runtimeArtefactsPath
        };

        IOptions<MatchServerManagerOptions> managerOptions = Options.Create(options);
        PortPlan ports = new (options);

        return new MatchServerManagerSupervisor
        (
            managerOptions,
            distribution,
            new UDPProxyService(managerOptions, ports, NullLogger<UDPProxyService>.Instance),
            new AddressResolver(managerOptions, NullLogger<AddressResolver>.Instance),
            new ArtefactsLocator(managerOptions),
            installationProcesses,
            ports,
            applicationLifetime,
            logger ?? NullLogger<MatchServerManagerSupervisor>.Instance,
            previousManager
        );
    }

    private sealed class RecordingInstallationProcesses : IInstallationProcesses
    {
        private int listCount;
        private int sweepCount;

        public int ListCount => Volatile.Read(ref listCount);

        public int SweepCount => Volatile.Read(ref sweepCount);

        public IReadOnlyList<int> List()
        {
            Interlocked.Increment(ref listCount);

            return [];
        }

        public void KillAll() => Interlocked.Increment(ref sweepCount);
    }

    private sealed class StoppableLifetime : IHostApplicationLifetime
    {
        private readonly CancellationTokenSource stopping = new ();

        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => stopping.Token;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() => stopping.Cancel();
    }
}
