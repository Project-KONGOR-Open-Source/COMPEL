namespace COMPEL.Services.Uptime;

/// <summary>
///     Keeps COMPEL running. Running COMPEL's executable starts this service, which starts COMPEL itself as its child, in the same terminal, and starts it again after any end that was not deliberate.
///     Whenever the service ends, it first ends every process still running from the installation COMPEL last reported, unless the last COMPEL was refused because another COMPEL holds that installation.
///     It has no settings and no output but one line each time it starts COMPEL again, and one if it cannot.
/// </summary>
internal static class UptimeSentryService
{
    // On Linux This Lets COMPEL End Everything Itself After A Hang-Up; On Windows COMPEL Has Already Ended By The Time The Service Hears Of A Closed Window, And The Kill And The Sweep Fit Within The Few Seconds Windows Gives A Closing Process
    private static readonly TimeSpan HangUpWait = TimeSpan.FromSeconds(3);

    // Opens No Session, So The Log File Is Only Created Or Written When The Service Has A Line To Add
    private static readonly Logger ServiceLogger = new (Path.Combine(AppContext.BaseDirectory, DeploymentManifest.LogFileName), opensSession: false);

    private static readonly Lock Gate = new ();

    // Ends The Delay Before A Restart Early Once The Service Is Told To Stop
    private static readonly ManualResetEventSlim StopRequested = new (false);

    // Set Once The End Has Run, For Whichever Of The Main Path And The Hang-Up Handlers Did Not Run It
    private static readonly ManualResetEventSlim Ended = new (false);

    private static Process? compel;

    private static volatile string? managerExecutablePath;

    private static volatile PreviousManager? lastManager;

    private static int toldToStop;

    private static int ending;

    private static bool IsToldToStop => Volatile.Read(ref toldToStop) is not 0;

    [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static extern int SendSignal(int processID, int signal);

    /// <summary>
    ///     Starts COMPEL with the service's own arguments, and starts it again after each end that was neither deliberate nor followed by a stop, and after each start that failed, then ends the installation's processes, unless another COMPEL holds the installation, and returns zero.
    ///     A closed window or terminal runs the same end inside its handler, after which Windows ends the service itself.
    /// </summary>
    public static int Run(string[] arguments)
    {
        // Each Marks The Service Told To Stop; On Linux Each Is Passed On To COMPEL, While On Windows Every Console Event Reaches COMPEL As Well
        using PosixSignalRegistration interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, OnStop);
        using PosixSignalRegistration quit = PosixSignalRegistration.Create(PosixSignal.SIGQUIT, OnStop);
        using PosixSignalRegistration terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, OnStop);
        using PosixSignalRegistration hangUp = PosixSignalRegistration.Create(PosixSignal.SIGHUP, OnHangUp);

        TimeSpan delay = TimeSpan.Zero;
        int? previousExitCode = null;

        while (true)
        {
            (int? exitCode, TimeSpan ranFor) = RunCOMPEL(arguments, previousExitCode);

            (SentryOutcome outcome, TimeSpan nextDelay) = SentryDecision.Decide(exitCode, IsToldToStop, ranFor, delay);

            if (outcome is SentryOutcome.End)
                break;

            // On Windows A Closing Window Ends COMPEL Moments Before The Service Hears Of It, So Whether The Service Has Been Told To Stop Is Read Again Once The Delay Has Passed, Together With The Start
            StopRequested.Wait(nextDelay);

            delay = nextDelay;

            // A Failed Start Keeps The Exit Code Of The Last COMPEL That Ran, Which The Next Start's Line Names
            previousExitCode = exitCode ?? previousExitCode;
        }

        End();

        return 0;
    }

    // Starts COMPEL Unless The Service Has Been Told To Stop, And Waits For Its End; Returns No Exit Code When It Was Not Started, After Which The Service Ends If It Was Told To Stop, And Otherwise Tries Again As After A Crash Soon After A Start
    private static (int? ExitCode, TimeSpan RanFor) RunCOMPEL(string[] arguments, int? previousExitCode)
    {
        // Each COMPEL Gets A Pipe Of Its Own, Whose End It Finds In Its Environment
        using AnonymousPipeServerStream pipe = new (PipeDirection.In, HandleInheritability.Inheritable);

        ProcessStartInfo startInfo = new (Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, DeploymentManifest.ApplicationExecutableFileName)) { UseShellExecute = false };

        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(argument);

        startInfo.Environment[SentryChannel.EnvironmentVariable] = pipe.GetClientHandleAsString();

        // A COMPEL Started Again Is Told Which Match Server Manager Was Launched Last, Which Its First Launch Ends
        if (lastManager is PreviousManager manager)
            startInfo.Environment[PreviousManager.EnvironmentVariable] = manager.ToString();

        else
            startInfo.Environment.Remove(PreviousManager.EnvironmentVariable);

        Process started;

        // The Stop Is Read Under The Same Lock As The Start, So A Stop Either Comes First And Nothing Starts, Or Comes After And Finds This COMPEL To End
        lock (Gate)
        {
            if (IsToldToStop)
                return (null, TimeSpan.Zero);

            // Written Before The Start, So It Never Meets The New COMPEL's Own Writes To The Log File, Whose First One Fails COMPEL's Start If The Two Collide
            if (previousExitCode is int exitCode)
                ServiceLogger.Log(LogCategory.Sentry, $"The Uptime Sentry Service Is Starting COMPEL Again After It Ended With Exit Code {exitCode}");

            try
            {
                started = Process.Start(startInfo) ?? throw new InvalidOperationException("No Process Was Started");
            }

            catch (Exception exception)
            {
                ServiceLogger.Log(LogCategory.Sentry, $"The Uptime Sentry Service Could Not Start COMPEL: {exception.Message}");

                return (null, TimeSpan.Zero);
            }

            compel?.Dispose();
            compel = started;

            // A Stop Marked While COMPEL Was Starting Can Have Come Before COMPEL Could Hear Of It, So The New COMPEL Is Ended Here, Before It Has Launched Anything
            if (IsToldToStop)
            {
                try { started.Kill(entireProcessTree: true); }
                catch (Exception) { }
            }
        }

        Stopwatch running = Stopwatch.StartNew();

        pipe.DisposeLocalCopyOfClientHandle();

        Task reading = Task.Run(() => Read(pipe));

        started.WaitForExit();

        TimeSpan ranFor = running.Elapsed;

        // COMPEL's End Of The Pipe Closes With COMPEL, So Its Last Reports Have Arrived Once The Reading Ends
        reading.Wait();

        return (started.ExitCode, ranFor);
    }

    // The Last Installation And Match Server Manager Reported Are Kept Across Restarts, So A COMPEL That Ends Before It Reports Either Still Leaves Them To The Sweep And To The Next COMPEL
    private static void Read(Stream pipe)
    {
        using StreamReader reader = new (pipe);

        while (reader.ReadLine() is string line)
        {
            if (SentryChannel.ReadInstallation(line) is string path)
                managerExecutablePath = path;

            else if (SentryChannel.ReadManager(line) is PreviousManager manager)
                lastManager = manager;
        }
    }

    private static void OnStop(PosixSignalContext context)
    {
        context.Cancel = true;

        Stop(context.Signal);
    }

    // A Closed Window Or Terminal; Windows Ends The Service Soon After This Handler Returns, Whatever It Does, So The End Runs Here
    private static void OnHangUp(PosixSignalContext context)
    {
        context.Cancel = true;

        Stop(context.Signal);
        End();
    }

    // Linux Can Deliver One Signal Twice, With Both Handlers Running At Once; Marking The Stop And Passing The Signal On Are Safe To Repeat, Since COMPEL Guards Its Own Handlers
    private static void Stop(PosixSignal signal)
    {
        Interlocked.Exchange(ref toldToStop, 1);

        StopRequested.Set();

        if (OperatingSystem.IsLinux())
            PassOn(signal);
    }

    private static void PassOn(PosixSignal signal)
    {
        int number = signal switch
        {
            PosixSignal.SIGHUP  => 1,
            PosixSignal.SIGINT  => 2,
            PosixSignal.SIGQUIT => 3,
            PosixSignal.SIGTERM => 15,
            _                   => throw new ArgumentOutOfRangeException(nameof(signal), signal, "The Uptime Sentry Service Passes On Only The Stop Signals And The Hang-Up")
        };

        lock (Gate)
        {
            if (compel is { HasExited: false } running)
                _ = SendSignal(running.Id, number);
        }
    }

    // Runs Once, From The Main Path Or A Hang-Up, Whichever Comes First; Any Other Waits Until It Has Finished, So The Service Never Ends Mid-Sweep
    private static void End()
    {
        if (Interlocked.Exchange(ref ending, 1) is not 0)
        {
            Ended.Wait();

            return;
        }

        try
        {
            Process? current;

            lock (Gate)
                current = compel;

            bool sweeps = true;

            if (current is not null)
            {
                if (current.WaitForExit(HangUpWait))
                    sweeps = SentryDecision.SweepsAfter(current.ExitCode);

                else
                {
                    // Whatever The Kill Meets, Such As COMPEL Ending Meanwhile, The Sweep Still Runs
                    try { current.Kill(entireProcessTree: true); }
                    catch (Exception) { }
                }
            }

            if (sweeps && managerExecutablePath is string path)
                new InstallationProcesses(path, NullLogger<InstallationProcesses>.Instance).KillAll();
        }

        finally
        {
            Ended.Set();
        }
    }
}
