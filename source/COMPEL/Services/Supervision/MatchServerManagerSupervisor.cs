namespace COMPEL.Services.Supervision;

/// <summary>
///     Launches and supervises the Heroes Of Newerth match server manager process.
///     It waits for the distribution to be synchronised, resolves the server address, then keeps the match server manager running, restarting it (with backoff) if it exits unexpectedly or fails to start in the first place.
///     The management interface drives <see cref="RequestStart"/>, <see cref="RequestStop"/>, and <see cref="RequestRestart"/>; once the host has stopped, <see cref="EndEverything"/> stops the match server manager and its spawned servers.
/// </summary>
public sealed class MatchServerManagerSupervisor : BackgroundService
{
    private static readonly TimeSpan RestartBackoff = TimeSpan.FromSeconds(5);

    // A Kill Works Asynchronously, So The Match Server Manager Is Given This Long To Go Before The Next Launch Lists The Installation's Processes
    private static readonly TimeSpan KillExitLimit = TimeSpan.FromSeconds(2);

    // The Match Server Manager A Crashed COMPEL Left Running Is Given This Long To Go Before The First Launch Lists The Installation's Processes
    private static readonly TimeSpan PreviousManagerExitLimit = TimeSpan.FromSeconds(10);

    private readonly MatchServerManagerOptions options;
    private readonly DistributionSynchronisationService distribution;
    private readonly UDPProxyService proxy;
    private readonly AddressResolver addressResolver;
    private readonly ArtefactsLocator artefacts;
    private readonly IInstallationProcesses installationProcesses;
    private readonly IHostApplicationLifetime applicationLifetime;
    private readonly ILogger<MatchServerManagerSupervisor> logger;
    private readonly SentryChannel? sentryChannel;

    private readonly SemaphoreSlim reconcileSignal = new (0, int.MaxValue);
    private readonly SemaphoreSlim lifecycleGate = new (1, 1);

    private volatile bool desiredRunning = true;
    private volatile bool managerRunning;
    private Process? managerProcess;
    private int? replacedManagerID;
    private PreviousManager? previousManager;
    private long lastAttemptTicks;

    // NULL, Or The End Of The Match Server Manager Whose Files Were Kept Last, Whose Error Stream File The Next Launch Copies Again
    private KeptManagerEnd? keptManagerEnd;

    // A Previous Match Server Manager Is Registered Only When One Was Named, So It Defaults To None; COMPEL Always Registers The Uptime Sentry Service's Channel
    public MatchServerManagerSupervisor(IOptions<MatchServerManagerOptions> options, DistributionSynchronisationService distribution, UDPProxyService proxy, AddressResolver addressResolver, ArtefactsLocator artefacts, IInstallationProcesses installationProcesses, PortPlan ports, IHostApplicationLifetime applicationLifetime, ILogger<MatchServerManagerSupervisor> logger, PreviousManager? previousManager = null, SentryChannel? sentryChannel = null)
    {
        this.options = options.Value;
        this.distribution = distribution;
        this.proxy = proxy;
        this.addressResolver = addressResolver;
        this.artefacts = artefacts;
        this.installationProcesses = installationProcesses;
        this.applicationLifetime = applicationLifetime;
        this.logger = logger;
        this.previousManager = previousManager;
        this.sentryChannel = sentryChannel;

        Ports = ports;
    }

    public PortPlan Ports { get; }

    public string? ServerAddress { get; internal set; }

    // Backed By A Volatile Flag Maintained By The Launch, Exit, And Stop Paths Rather Than Reading "Process.HasExited" Live: The Management Interface And Health Checks Read This From Other Threads, And Touching A "Process" Instance That The Launch Or Stop Path Is Concurrently Disposing Would Throw
    public bool IsRunning => managerRunning;

    /// <summary>
    ///     Whether the match server manager is intended to be running. Distinct from <see cref="IsRunning"/>: a crashed match server manager reports <see cref="IsRunning"/> as <see langword="false"/> while this stays <see langword="true"/> because the reconcile loop will relaunch it. The management interface requires this to be <see langword="false"/> before a synchronisation is accepted.
    /// </summary>
    public bool DesiredRunning => desiredRunning;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The Host Stops The Web Server Before This Service, And The Web Server Waits For A Restart Still Being Answered, So The Supervision Follows The Application's Stop Instead, And Nothing Is Launched Once COMPEL Is Stopping
        using CancellationTokenSource stopping = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, applicationLifetime.ApplicationStopping);

        await Supervise(stopping.Token).ConfigureAwait(false);
    }

    private async Task Supervise(CancellationToken stoppingToken)
    {
        logger.LogInformation("Waiting For The Match Server Distribution To Be Ready");

        try { await distribution.WaitUntilReady(stoppingToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }

        // Prerequisites Belong To The Machine Rather Than To The Distribution, So They Are Checked Once, Before The First Launch; Without One, The Match Server Manager Would Fail With The Operating System's Own, Far Less Helpful, Message
        PrerequisitesCheckResult prerequisites;

        try { prerequisites = await PrerequisitesCheck.Run(distribution.InstallationDirectory, stoppingToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }

        switch (prerequisites.Outcome)
        {
            case PrerequisitesCheckOutcome.Installed:
                logger.LogInformation("INIT: Every Prerequisite Is Installed");
                break;

            case PrerequisitesCheckOutcome.Missing:
                logger.LogError("FAIL: Missing Prerequisites; The Match Server Manager Will Not Be Launched");
                logger.LogError("{Report}", prerequisites.Report);
                return;

            default:
                logger.LogError("FAIL: The Prerequisites Check Could Not Run :: {Report}; The Match Server Manager Will Not Be Launched", prerequisites.Report);
                return;
        }

        // Resolve The Advertised Address, Retrying With Backoff Rather Than Giving Up: A Transient Failure (For Example A DNS Hiccup Or A Public-IP Lookup Timing Out) At Startup Must Not Permanently Disable The Supervisor While COMPEL Keeps Running And Reporting Success
        while (stoppingToken.IsCancellationRequested is false)
        {
            try
            {
                ServerAddress = await addressResolver.ResolveServerAddress(stoppingToken).ConfigureAwait(false);

                break;
            }

            catch (OperationCanceledException)
            {
                return;
            }

            catch (Exception exception)
            {
                logger.LogError(exception, "Unable To Resolve The Server Address; Retrying In {Seconds} Second(s)", RestartBackoff.TotalSeconds);

                try { await Task.Delay(RestartBackoff, stoppingToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }

        if (stoppingToken.IsCancellationRequested)
            return;

        LogPortAllocation();

        // When The Proxy Is Enabled The Match Server Manager Advertises Public Ports (The Local Ports Raised By "PortPlan.ProxyPublicOffset") That Only Work If The Proxy Bound Them
        // If No Forwarder Could Bind, Launching The Match Server Manager Would Register Unreachable Public Ports With The Master Server, So The Launch Is Refused Instead
        if (options.UseProxy)
        {
            bool proxyReady;

            try { proxyReady = await proxy.WaitUntilReady(stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }

            if (proxyReady is false)
            {
                logger.LogError("The Proxy Is Enabled But No Public Port Could Be Bound; The Match Server Manager Will Not Be Launched");

                return;
            }
        }

        // Event-Driven Reconcile Loop: Each Pass Brings The Process State Into Line With The Desired State, Then Waits For The Next Change (A Process Exit Or A Management Interface Request)
        // Whenever The Match Server Manager Should Be Running But Isn't, The Wait Is Bounded By "RestartBackoff" So A Launch Failure (For Example A Missing Executable) Retries Automatically Instead Of Stalling Forever With No Signal To Wake It
        while (stoppingToken.IsCancellationRequested is false)
        {
            await Reconcile(stoppingToken).ConfigureAwait(false);

            TimeSpan wakeTimeout = desiredRunning && IsRunning is false ? RestartBackoff : Timeout.InfiniteTimeSpan;

            try { await reconcileSignal.WaitAsync(wakeTimeout, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task Reconcile(CancellationToken stoppingToken)
    {
        try { await lifecycleGate.WaitAsync(stoppingToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }

        try
        {
            // Once COMPEL Is Stopping Nothing More Is Launched, Even After A Restart That Held The Gate Until Now; The End After The Host's Stop Ends Whatever Runs
            if (stoppingToken.IsCancellationRequested)
                return;

            if (desiredRunning && IsRunning is false)
            {
                // Never Launch While A Synchronisation Is Rewriting The Installation Directory: The Servers Would Hold Files The Synchronisation Is Replacing
                // The Reconcile Loop Retries After The Backoff
                // This Is Not Counted As A Launch Attempt, So The Backoff Is Not Consumed While Waiting
                if (distribution.IsSynchronising)
                    return;

                long elapsed = Environment.TickCount64 - lastAttemptTicks;

                if (lastAttemptTicks is not 0 && elapsed < RestartBackoff.TotalMilliseconds)
                {
                    TimeSpan wait = RestartBackoff - TimeSpan.FromMilliseconds(elapsed);

                    logger.LogWarning("Restarting The Match Server Manager In {Seconds:F0} Second(s)", wait.TotalSeconds);

                    try { await Task.Delay(wait, stoppingToken).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return; }
                }

                // Recorded Before The Attempt, Not Only On Success, So A Launch That Throws Still Enforces The Backoff On The Next Attempt Rather Than Retrying In A Tight Loop
                lastAttemptTicks = Environment.TickCount64;

                LaunchProcess(stoppingToken);
            }

            // Not Only While The Match Server Manager Runs: Match Servers Left By One That Crashed Still End At A Stop
            else if (desiredRunning is false)
            {
                await StopProcess().ConfigureAwait(false);
            }
        }

        catch (Exception exception)
        {
            logger.LogError(exception, "Failed To Reconcile The Match Server Manager State");
        }

        finally
        {
            lifecycleGate.Release();
        }
    }

    internal void LaunchProcess(CancellationToken stoppingToken)
    {
        string executable = distribution.ManagerExecutablePath;

        if (File.Exists(executable) is false)
            throw new FileNotFoundException($@"Match Server Manager's Executable Was Not Found At ""{executable}""");

        // The Synchronised Server Binary Arrives Without The Unix Execute Bit, So It Is Set Here Before Every Launch (On Windows This Is A No-Op)
        EnsureExecutable(executable);

        string address = ServerAddress ?? throw new InvalidOperationException("The Server Address Has Not Been Resolved");

        // The Field Is Cleared As Soon As The Previous Process Is Disposed So A Launch That Throws Below Cannot Leave The Stop And Restart Paths Touching A Disposed Object
        Process? previous = Interlocked.Exchange(ref managerProcess, null);

        if (previous is not null)
        {
            previous.Exited -= OnProcessExited;
            previous.Dispose();
        }

        // Best-Effort: Heroes Of Newerth Creates Its Own Artefacts Directory On Launch, So A Failure To Pre-Create It (For Example A Permissions Issue On The Home Directory) Must Not Block The Launch
        try { Directory.CreateDirectory(artefacts.ArtefactsDirectory); }
        catch (Exception exception) { logger.LogDebug(exception, "Could Not Pre-Create The Artefacts Directory {Directory}", artefacts.ArtefactsDirectory); }

        // The Match Server Manager And Its Match Servers Run COMPEL's Configuration File At The End Of Their Start-Up, So It Is Rewritten Before Every Launch, Once Synchronisation Has Settled The Installation
        try { CustomConfiguration.Write(distribution.InstallationDirectory); }
        catch (Exception exception) { logger.LogWarning(exception, "Could Not Write The Custom Configuration File Into {Directory}", distribution.InstallationDirectory); }

        EndPreviousManager();

        // Ending The Previous Match Server Manager Can Take Seconds, In Which COMPEL May Have Begun Stopping Or Been Asked To Stop The Match Server Manager; Nothing Is Launched Then
        if (stoppingToken.IsCancellationRequested || desiredRunning is false)
            return;

        // Every Process Of The Installation Still Running Is Passed On, And The New Match Server Manager Takes Back Those That Are Its Match Servers
        // A Launch Follows The Previous Match Server Manager's Exit, Or A Stop Or Restart That Ended It; One That Was Still Running After Its Kill Is Left Out, This Once
        IReadOnlyList<int> survivors = Survivors(installationProcesses.List(), replacedManagerID);

        replacedManagerID = null;

        if (survivors.Count > 0)
            logger.LogInformation("Passing This Installation's Surviving Processes ({Survivors}) To The Match Server Manager", string.Join(", ", survivors));

        string[] arguments = ManagerArguments.Build(options, Ports, address, addressResolver.MasterServerHostAndPort, addressResolver.MasterServerUsesHTTPS, artefacts.ArtefactsDirectory, survivors);

        ProcessStartInfo startInfo = new (executable)
        {
            WorkingDirectory = distribution.InstallationDirectory,
            UseShellExecute = false
        };

        // Windows Receives The Command Line Verbatim, So Heroes Of Newerth Sees The Literal Quotes Around The "-execute" Payload
        // On Linux ".NET" Strips Grouping Quotes From A Joined String, So Each Argument Is Passed Individually Via "ArgumentList" And The Payload Retains Its Own Literal Quotes When Heroes Of Newerth Rejoins Its Command Line
        if (OperatingSystem.IsWindows())
            startInfo.Arguments = string.Join(' ', arguments);
        else
            foreach (string argument in arguments)
                startInfo.ArgumentList.Add(argument);

        Process process = new () { StartInfo = startInfo, EnableRaisingEvents = true };

        process.Exited += OnProcessExited;

        // As Late As Possible, So That The Copy Misses Only What Surviving Match Servers Write During The New Match Server Manager's Own Start-Up
        KeptManagerEnd? copiedManagerEnd = KeepManagerErrorStreamAgain();

        if (process.Start() is false)
            throw new InvalidOperationException("The Match Server Manager Process Failed To Start");

        // Only A Match Server Manager That Started Empties The File, So A Launch That Failed Leaves The Next One To Copy It Again; One That Has Already Exited And Had Its Own Files Kept Is Left Alone
        Interlocked.CompareExchange(ref keptManagerEnd, null, copiedManagerEnd);

        managerProcess = process;
        managerRunning = true;

        logger.LogInformation("Launched The Match Server Manager (Process {ProcessID})", process.Id);

        // The Uptime Sentry Service Hands The Match Server Manager Launched Last On To The COMPEL It Starts Again After A Crash
        if (sentryChannel is not null && ProcessStartTime.Of(process.Id) is long startTime)
            sentryChannel.ReportManager(new PreviousManager(process.Id, startTime));

        // If The Process Exited Between "Start" And Now, The "Exited" Event May Have Already Run And Cleared The Running Flag Before This Method Set It
        // Re-Check So An Instantly-Exiting Match Server Manager Does Not Leave The State Stuck Reporting Running With No Live Process, And Wake The Reconcile Loop To Apply The Backoff And Relaunch
        if (process.HasExited)
        {
            managerRunning = false;

            reconcileSignal.Release();
        }
    }

    /// <summary>
    ///     Ensures the executable carries the Unix execute bit before it is launched. This is a no-op on Windows, where the concept does not apply.
    /// </summary>
    private void EnsureExecutable(string path)
    {
        try
        {
            ExecutePermission.Grant(path);
        }

        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could Not Set The Execute Bit On {Path}", path);
        }
    }

    /// <summary>
    ///     The installation's running processes to pass on to a new match server manager: every one but the match server manager being replaced, when it was still running after its kill.
    /// </summary>
    internal static IReadOnlyList<int> Survivors(IReadOnlyList<int> installationProcesses, int? replacedManagerID)
        => [.. installationProcesses.Where(processID => processID != replacedManagerID)];

    /// <summary>
    ///     At the first launch, ends the match server manager a crashed COMPEL left running, when it still runs with the start time it was handed on with.
    ///     It is killed alone, since its match servers are passed on to the new match server manager, and one that may still run after the wait is left out of them.
    ///     Whatever its end, the console log and the error stream file it left are then kept, since the new match server manager would overwrite or empty them.
    /// </summary>
    internal void EndPreviousManager()
    {
        PreviousManager? previous = previousManager;

        if (previous is null)
            return;

        // Every Later Launch Follows A Match Server Manager This COMPEL Launched
        previousManager = null;

        EndManager(previous);

        // The New Match Server Manager Would Overwrite The Console Log And Empty The Error Stream File, And The One Still Running After Its Kill May Hold The Log Open, Which Only Fails Its Keep
        KeepManagerFiles(DateTime.UtcNow, exitCode: null);
    }

    /// <summary>
    ///     Keeps the console log and the error stream file of a match server manager that exited unexpectedly, or that a crashed COMPEL left running, and has the next launch copy the error stream file again, as surviving match servers keep writing to it until the new match server manager empties it.
    /// </summary>
    private void KeepManagerFiles(DateTime endedAtUTC, int? exitCode)
    {
        KeptManagerLog.Keep(artefacts.ManagerDirectory, endedAtUTC, exitCode, logger);

        Interlocked.Exchange(ref keptManagerEnd, new KeptManagerEnd(endedAtUTC, exitCode));
    }

    /// <summary>
    ///     Copies the error stream file of the match server manager whose files were kept last again, replacing its copy, so that the copy holds what surviving match servers wrote to it until the new match server manager empties it at its start.
    ///     Returns the end of that match server manager, or <see langword="null"/> when no copy is due, for the launch to clear once the new match server manager has started.
    /// </summary>
    private KeptManagerEnd? KeepManagerErrorStreamAgain()
    {
        KeptManagerEnd? end = Volatile.Read(ref keptManagerEnd);

        if (end is not null)
            KeptManagerLog.KeepErrorStreamAgain(artefacts.ManagerDirectory, end.EndedAtUTC, end.ExitCode, logger);

        return end;
    }

    private void EndManager(PreviousManager previous)
    {
        bool gone = false;
        bool exited = false;

        try
        {
            bool ended = previous.EndIfStillRunning(ProcessStartTime.Of, processID =>
            {
                try
                {
                    using Process process = Process.GetProcessById(processID);

                    // On Windows The Process's Handle Is Opened Here And Kept, So The Start Time, The Kill, And The Wait Use The Same Handle, And The Number Cannot Be Reused While It Is Open
                    if (OperatingSystem.IsWindows())
                        _ = process.SafeHandle;

                    // The Start Time Is Read Again Just Before The Kill, So A Process That Took Over The Number Meanwhile Is Not Killed
                    long? startTime = OperatingSystem.IsWindows() ? process.StartTime.ToUniversalTime().Ticks : ProcessStartTime.Of(processID);

                    if (startTime != previous.StartTime)
                    {
                        gone = true;

                        return;
                    }

                    process.Kill(entireProcessTree: false);

                    exited = process.WaitForExit(PreviousManagerExitLimit);
                }

                // The Process Is Looked Up Or Killed After It Has Gone
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
                {
                    gone = true;
                }
            });

            // A Match Server Manager That Has Gone By Itself Leaves Nothing To End
            if (ended is false || gone)
                return;

            if (exited)
            {
                logger.LogInformation("Ended The Match Server Manager (Process {ProcessID}) That The Previous COMPEL Left Running", previous.ProcessID);

                return;
            }

            logger.LogWarning("The Match Server Manager (Process {ProcessID}) Is Still Running After It Was Killed", previous.ProcessID);
        }

        catch (Exception exception)
        {
            logger.LogWarning(exception, "Failed To End The Match Server Manager (Process {ProcessID}) That The Previous COMPEL Left Running", previous.ProcessID);
        }

        // Like A Match Server Manager Being Replaced, One That May Still Run Is Not Passed On
        replacedManagerID = previous.ProcessID;
    }

    /// <summary>
    ///     Ends everything: asks the match server manager to quit and, once it has answered, waits for it to exit, for as long as it takes; kills its process tree if it does not answer; and always sweeps every process of the installation that is left.
    ///     A deliberate end is not logged as an unexpected exit; with no match server manager running, only the sweep is left to do.
    /// </summary>
    private async Task StopProcess()
    {
        Process? process = Interlocked.Exchange(ref managerProcess, null);

        if (process is not null)
            process.Exited -= OnProcessExited;

        bool swept = false;

        try
        {
            try
            {
                if (process is not null && process.HasExited is false)
                {
                    logger.LogInformation("Stopping The Match Server Manager (Process {ProcessID})", process.Id);

                    await ManagerEnding.EndEverything(() => RequestQuit(process.Id), async () =>
                    {
                        await process.WaitForExitAsync().ConfigureAwait(false);

                        return process.ExitCode;
                    }, () =>
                    {
                        if (process.HasExited)
                            return;

                        process.Kill(entireProcessTree: true);
                        process.WaitForExit(KillExitLimit);
                    }, () =>
                    {
                        swept = true;

                        installationProcesses.KillAll();
                    }, logger).ConfigureAwait(false);
                }
            }

            finally
            {
                // The Sweep Holds On Every Path: Without A Match Server Manager Running, And When Something Threw Before The End Reached It
                if (swept is false)
                    installationProcesses.KillAll();
            }
        }

        catch (Exception exception)
        {
            logger.LogWarning(exception, "Failed To Stop The Match Server Manager Cleanly");
        }

        finally
        {
            // Cleared Only Once Everything Has Ended, So A Synchronisation Is Still Refused While The Match Server Manager Quits
            managerRunning = false;

            if (process is not null)
            {
                // A Match Server Manager Still Running After Its Kills Is Not Passed On To The Next One As A Survivor
                if (IsStillRunning(process))
                {
                    logger.LogWarning("The Match Server Manager (Process {ProcessID}) Is Still Running After It Was Killed", process.Id);

                    replacedManagerID = process.Id;
                }

                process.Dispose();
            }
        }
    }

    // A Process Whose State Cannot Be Read Counts As Running, So It Is Never Passed On
    private static bool IsStillRunning(Process process)
    {
        try { return process.HasExited is false; }
        catch (Exception) { return true; }
    }

    // The Folder Is Worked Out At Each End, So A Folder The Engine Would Refuse Fails Only The Request, Which Then Falls Back To The Kill
    // The Host's Stopping Token Is Already Cancelled At A Stop, So The Request Takes None, And Only Its Own Time Limit Bounds It
    private Task<bool> RequestQuit(int processID)
        => new ControlPlaneClient(InstallationCode.ControlPlaneFolder(distribution.InstallationDirectory)).RequestQuit(processID, ManagerEnding.QuitLimit, CancellationToken.None);

    internal void OnProcessExited(object? sender, EventArgs eventArguments)
        => OnManagerExited(ReadExitCode(sender));

    /// <summary>
    ///     Handles an exit of the match server manager with <paramref name="exitCode"/>, or <see langword="null"/> when its exit code could not be read: while it is meant to be running, logs the exit and keeps its files, and either way wakes the reconcile loop.
    /// </summary>
    internal void OnManagerExited(int? exitCode)
    {
        managerRunning = false;

        if (desiredRunning)
        {
            LogExit(exitCode);
            KeepManagerFiles(DateTime.UtcNow, exitCode);
        }

        reconcileSignal.Release();
    }

    // The Process Object Can Be Disposed By A Concurrent Stop Or Relaunch, In Which Case The Exit Code Is No Longer Readable
    private static int? ReadExitCode(object? sender)
    {
        try { return sender is Process process ? process.ExitCode : null; }
        catch (InvalidOperationException) { return null; }
    }

    private void LogExit(int? exitCode)
    {
        if (exitCode is not int code)
            logger.LogWarning("The Match Server Manager Exited, And Its Exit Code Could Not Be Read");

        else if (ManagerExit.IsZero(code))
            logger.LogInformation("The Match Server Manager Exited With Code 0 And Is Launched Again");

        else
            logger.LogWarning("{ManagerExit}", ManagerExit.Describe(code, Ports));
    }

    /// <summary>
    ///     Requests that the match server manager be running.
    /// </summary>
    public void RequestStart()
    {
        desiredRunning = true;

        reconcileSignal.Release();
    }

    /// <summary>
    ///     Requests that the match server manager be stopped and kept stopped.
    /// </summary>
    public void RequestStop()
    {
        desiredRunning = false;

        reconcileSignal.Release();
    }

    /// <summary>
    ///     Requests that the match server manager be restarted. Ending everything lets the reconcile loop relaunch it, with nothing left to pass on.
    ///     Acquires the same lifecycle gate as <see cref="Reconcile"/> so this cannot race a concurrent launch or stop for the same process.
    /// </summary>
    public async Task RequestRestart(CancellationToken cancellationToken)
    {
        desiredRunning = true;

        await lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await StopProcess().ConfigureAwait(false);
        }

        finally
        {
            lifecycleGate.Release();
        }

        reconcileSignal.Release();
    }

    /// <summary>
    ///     Begins a synchronisation in the background unless <paramref name="refuses"/> returns <see langword="true"/>, and returns whether it began.
    ///     Both the decision and the raising of the synchronising flag hold the same lifecycle gate as <see cref="Reconcile"/>, so no launch can come between them.
    /// </summary>
    public async Task<bool> BeginSynchronisation(Func<bool> refuses, CancellationToken cancellationToken)
    {
        await lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (refuses())
                return false;

            distribution.BeginSynchronising(applicationLifetime.ApplicationStopping);

            return true;
        }

        finally
        {
            lifecycleGate.Release();
        }
    }

    /// <summary>
    ///     Ends the match server manager and every process of its installation once the host has stopped.
    ///     It first waits for a launch, a stop, or a restart in progress, and nothing is launched after it, since the host is stopping by then.
    /// </summary>
    public async Task EndEverything()
    {
        await lifecycleGate.WaitAsync().ConfigureAwait(false);

        try
        {
            await StopProcess().ConfigureAwait(false);
        }

        finally
        {
            lifecycleGate.Release();
        }
    }

    private void LogPortAllocation()
    {
        logger.LogInformation
        (
            "Match Server Manager Configured: {Instances} Instance(s), Server Address {ServerAddress}, Master Server {MasterServer}",
            options.Instances, ServerAddress, options.MasterServer
        );

        logger.LogInformation
        (
            "Port Allocation: Game {LocalGameStart}-{LocalGameEnd}, Voice {LocalVoiceStart}-{LocalVoiceEnd}, Public Game {PublicGameStart}-{PublicGameEnd}, Public Voice {PublicVoiceStart}-{PublicVoiceEnd}, Ping {PingPort}, Match Server Manager {ManagerPort}{ProxyNote}",
            Ports.LocalGameStart, Ports.LocalGameEnd, Ports.LocalVoiceStart, Ports.LocalVoiceEnd,
            Ports.PublicGameStart, Ports.PublicGameEnd, Ports.PublicVoiceStart, Ports.PublicVoiceEnd,
            Ports.PingPort, Ports.ManagerPort, Ports.UseProxy ? " (Proxy Enabled)" : string.Empty
        );

        logger.LogInformation("Runtime Artefacts Directory: {Directory}", artefacts.ArtefactsDirectory);
    }

    private sealed record KeptManagerEnd(DateTime EndedAtUTC, int? ExitCode);
}
