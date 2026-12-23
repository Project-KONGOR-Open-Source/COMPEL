// Running The Executable Starts The Uptime Sentry Service, Which Starts COMPEL Itself As Its Child And Passes It One End Of A Pipe In The Environment
using SentryChannel? sentryChannel = SentryChannel.OpenFromEnvironment();

if (sentryChannel is null)
    return UptimeSentryService.Run(args);

// A COMPEL Started Again After It Ended Unexpectedly Is Told Which Match Server Manager It Left Running, Which Its First Launch Ends
// The Variable Leaves COMPEL's Environment At Once, So Neither The Match Server Manager Nor The Update Script Inherits It
PreviousManager? previousManager = PreviousManager.Parse(Environment.GetEnvironmentVariable(PreviousManager.EnvironmentVariable));

Environment.SetEnvironmentVariable(PreviousManager.EnvironmentVariable, null);

// Configuration Is A Single Self-Describing "COMPEL.json" File Beside The Executable; On First Run It Is Created With Defaults And The Process Stops So The Operator Can Configure It
// This Path Runs Before The Logger Exists Because The Release Workflow Runs The Published Binary Once To Generate The Shipped Configuration File And Fails If Anything Else Is Left Behind
if (ConfigurationLoader.Exists() is false)
{
    ConfigurationLoader.CreateDefault();

    Console.WriteLine($@"Created A Default Configuration File At ""{ConfigurationLoader.ResolvePath()}""; Set At Least ""UserName"" And ""Password"", Then Start COMPEL Again");

    return ExitCodes.DeliberateEnd;
}

// Every Message From Here On Goes Through The Logger So The Console And "COMPEL.log" Carry The Same Session, Opened By A Session Header
string logFilePath = Path.Combine(AppContext.BaseDirectory, DeploymentManifest.LogFileName);

Logger logger;

try
{
    logger = new Logger(logFilePath);
}

catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
{
    Console.WriteLine($@"COMPEL Could Not Open Its Log File ""{logFilePath}"": {exception.Message}");

    return ExitCodes.DeliberateEnd;
}

ConfigurationFile configuration;

try
{
    configuration = ConfigurationLoader.Load();
}

catch (InvalidOperationException exception)
{
    logger.Log(LogCategory.Initialise, exception.Message);
    logger.Log(LogCategory.Initialise, $@"Fix Or Delete ""{ConfigurationLoader.ResolvePath()}"" And Start COMPEL Again");

    return ExitCodes.DeliberateEnd;
}

string installationDirectory = DistributionSynchronisationService.ResolveInstallationDirectory(new CDNOptions().InstallationDirectory);

// COMPEL Mirrors The Match Server Distribution Into Its Installation Directory, So It Refuses To Start From A Directory Whose Contents Are Neither An Existing Installation Nor A Fresh Deployment; The Synchronisation's Deletion Pass Would Otherwise Remove Unrelated Files
LocationGuard.Result locationSafety = LocationGuard.AssessLocationSafety(installationDirectory);

logger.Log(LogCategory.Guard, locationSafety.Reason);

if (locationSafety.Verdict is LocationSafetyVerdict.Unsafe)
{
    foreach (string foreignEntry in LocationGuard.ApplyForeignEntriesDisplayCap(locationSafety.ForeignEntries))
        logger.Log(LogCategory.Guard, foreignEntry);

    logger.Log(LogCategory.Guard, "COMPEL Will Not Start From This Directory Because It Contains The Unrelated Entries Listed Above, Which The Distribution Synchronisation Would Delete");
    logger.Log(LogCategory.Guard, "Move COMPEL To An Empty Directory Or To An Existing Match Server Installation, Then Start It Again");

    return ExitCodes.DeliberateEnd;
}

// The Management Interface Port Is Validated Here, Ahead Of Kestrel, So An Out-Of-Range Value Produces A Clear Message Rather Than An Unhandled Bind Failure Or A Silent Bind To An Arbitrary Ephemeral Port
if (configuration.ManagementInterfacePort.Value is < 1 or > 65535)
{
    logger.Log(LogCategory.Initialise, $"The Configured Management Interface Port ({configuration.ManagementInterfacePort.Value}) Is Invalid; It Must Be Between 1 And 65535");
    logger.Log(LogCategory.Initialise, $@"Fix ""{ConfigurationLoader.ResolvePath()}"" And Start COMPEL Again");

    return ExitCodes.DeliberateEnd;
}

// COMPEL Mirrors The Distribution Into Its Installation Directory And Rewrites Its Own Files During A Self-Update, So Write Access Is A Requirement
// The Match Server Manager And Its Match Servers Write Their Replays, Logs, And Settings Beneath The Artefacts Directory, And Report A Failure To Do So Only In Logs They Cannot Write Either, So Write Access Is A Requirement There Too
// Checked Up-Front Because The Alternative Is A Permission Failure Surfacing Part-Way Through A Multi-Gigabyte Synchronisation Or During An Update That Has Already Replaced Some Files
string artefactsDirectory = new ArtefactsLocator(Options.Create(new MatchServerManagerOptions { RuntimeArtefactsPath = configuration.RuntimeArtefactsPath.Value })).ArtefactsDirectory;

if (WriteAccessGuard.FindUnwritableDirectory(installationDirectory, artefactsDirectory) is string unwritableDirectory)
{
    logger.Log(LogCategory.Guard, $@"COMPEL Cannot Write To ""{unwritableDirectory}""");

    if (unwritableDirectory == installationDirectory)
    {
        logger.Log(LogCategory.Guard, "The Distribution Synchronisation, The Log And Lock Files, And The Self-Update All Require Write Access To That Directory");
        logger.Log(LogCategory.Guard, OperatingSystem.IsWindows() ? "Move COMPEL To A Directory The Host Account Can Write To, Then Start It Again" : "Grant The Account Running COMPEL Write Access To That Directory, Then Start It Again");
    }

    else
    {
        logger.Log(LogCategory.Guard, "The Match Server Manager And Its Match Servers Write Their Replays, Logs, And Settings Beneath That Directory");
        logger.Log(LogCategory.Guard, @"Grant The Account Running COMPEL Write Access To That Directory, Or Set ""RuntimeArtefactsPath"" To A Directory It Can Write To, Then Start It Again");
    }

    return ExitCodes.DeliberateEnd;
}

// Refuse To Start If Another COMPEL Instance Is Already Running Against This Installation
string lockFilePath = Path.Combine(AppContext.BaseDirectory, DeploymentManifest.LockFileName);

if (SingleInstanceGuard.TryAcquire(lockFilePath, out SingleInstanceGuard singleInstanceGuard) is false)
{
    logger.Log(LogCategory.Guard, "Another COMPEL Instance Is Already Running Against This Installation");

    // Tells The Uptime Sentry Service To End Without Ending The Installation's Processes, Which Are The Other COMPEL's
    return ExitCodes.InstallationHeldElsewhere;
}

string managerExecutablePath = Path.Combine(installationDirectory, HeroesOfNewerthExecutable.FileName);

// Reported Only Once The Lock Is Held, So The Service Of A Second COMPEL Started By Mistake Has Nothing To Sweep And The First One's Matches Play On
sentryChannel.ReportInstallation(managerExecutablePath);

// Check For A Newer COMPEL Release And Offer To Self-Update Before Any Services Start
// This Runs After The Single-Instance Lock So No Other COMPEL Process Holds The Files The Update Script Replaces; An Accepted Update Exits Into The Update Script And Never Returns
// The Host's Logging Does Not Exist Yet; Listing The Installation's Processes Logs Only Below The Level The Host Shows
await UpdateGate.CheckForUpdates(logger, singleInstanceGuard, new InstallationProcesses(managerExecutablePath, NullLogger<InstallationProcesses>.Instance));

// "CreateSlimBuilder" Initialises The Host With Only The Features Native AOT Needs, Keeping The Published Binary Small
WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(args);

builder.WebHost.UseUrls($"http://0.0.0.0:{configuration.ManagementInterfacePort.Value}");

// Options: The Host-Facing Settings Come From "COMPEL.json", And The Processors From COMPEL's Processor Affinity (Validated At Startup); The Infrastructure Settings Use Built-In Defaults
builder.Services.AddSingleton<IValidateOptions<MatchServerManagerOptions>, MatchServerManagerOptionsValidator>();
builder.Services.AddSingleton<IValidateOptions<CDNOptions>, CDNOptionsValidator>();

builder.Services.AddOptions<MatchServerManagerOptions>().Configure(options =>
{
    options.UserName             = configuration.UserName.Value;
    options.Password             = configuration.Password.Value;
    options.Instances            = configuration.Instances.Value;
    options.WarmInstancesTarget  = configuration.WarmInstancesTarget.Value;
    options.Gateway              = configuration.Gateway.Value;
    options.MasterServer         = configuration.MasterServer.Value;
    options.Location             = configuration.Location.Value;
    options.ServerNamePrefix     = configuration.ServerNamePrefix.Value;
    options.UseProxy             = configuration.UseProxy.Value;
    options.PortRangeOffset      = configuration.PortRangeOffset.Value;
    options.RuntimeArtefactsPath = configuration.RuntimeArtefactsPath.Value;

    // On Windows The Match Server Manager Uses One Processor Group, Which COMPEL's Affinity Mask Describes; On Linux It Uses Every Processor The Kernel Lets COMPEL Use, Which That Mask Holds Only Up To The 64th, So The Kernel Is Asked Directly
    if (OperatingSystem.IsWindows())
    {
        using Process process = Process.GetCurrentProcess();

        options.Processors = ManagerArguments.AllowedProcessors(BitConverter.GetBytes((long) process.ProcessorAffinity));
    }

    else if (OperatingSystem.IsLinux())
        options.Processors = ManagerArguments.AllowedProcessorsOnLinux();

    else
        throw new PlatformNotSupportedException("COMPEL Hosts Match Servers On Windows And Linux Only");
}).ValidateOnStart();

builder.Services.AddOptions<ManagementInterfaceOptions>().Configure(options => options.AuthenticationToken = configuration.ManagementInterfaceAuthenticationToken.Value);

builder.Services.AddOptions<CDNOptions>().Configure(options =>
{
    options.Host            = AddressValidation.NormaliseCDNURL(configuration.CDN.Value);
    options.Synchronisation = configuration.CDNSynchronisation.Value;
}).ValidateOnStart();

// JSON: Source-Generated Serialisation Metadata For The Minimal-API Responses (Required Under Native AOT)
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, ManagementInterfaceJSONContext.Default));

// Logging: The Hosted Services Log Through The Same Logger As The Start-Up Messages, So The Console And The Log File Read As One Stream
// Level Filtering Stays With The Host; Framework Chatter Is Limited To Warnings Except For The Lifetime Messages That Mark The Host Starting And Stopping
builder.Logging.ClearProviders();
builder.Logging.AddProvider(new LoggerProvider(logger));
builder.Logging.SetMinimumLevel(LogLevel.Information);
builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Information);

// The Port Plan Is A Pure Function Of The Options, So It Is Registered Once As The Single Source Of Truth Shared By The Supervisor, The Proxy, And The Ping Responder
builder.Services.AddSingleton(serviceProvider => new PortPlan(serviceProvider.GetRequiredService<IOptions<MatchServerManagerOptions>>().Value));
builder.Services.AddSingleton<AddressResolver>();
builder.Services.AddSingleton<ArtefactsLocator>();
builder.Services.AddSingleton<IInstallationProcesses>(serviceProvider => new InstallationProcesses(managerExecutablePath, serviceProvider.GetRequiredService<ILogger<InstallationProcesses>>()));
builder.Services.AddSingleton<DistributionSynchronisationService>();
builder.Services.AddSingleton<MatchServerManagerSupervisor>();
builder.Services.AddSingleton<UDPProxyService>();
builder.Services.AddSingleton<UDPPingResponder>();

// Registered Only When One Was Named; Without It, The Supervisor Takes None
if (previousManager is not null)
    builder.Services.AddSingleton(previousManager);

// The Supervisor Reports Each Match Server Manager It Launches To The Uptime Sentry Service
builder.Services.AddSingleton(sentryChannel);

// Hosted Services; The Stateful Singletons Are Re-Registered As Hosted Services So The Management Interface And The Health Checks Can Resolve Them To Read Their Live State
builder.Services.AddHostedService(serviceProvider => serviceProvider.GetRequiredService<DistributionSynchronisationService>());
builder.Services.AddHostedService(serviceProvider => serviceProvider.GetRequiredService<MatchServerManagerSupervisor>());
builder.Services.AddHostedService(serviceProvider => serviceProvider.GetRequiredService<UDPProxyService>());
builder.Services.AddHostedService(serviceProvider => serviceProvider.GetRequiredService<UDPPingResponder>());
builder.Services.AddHostedService<MaintenanceService>();

// Health Checks; The Ping Responder And Proxy Checks Surface A Port-Bind Failure Via "/health" Instead Of It Being Visible Only In A Log Line
builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), [ "live" ])
    .AddCheck<UDPPingResponderHealthCheck>("ping-responder")
    .AddCheck<UDPProxyServiceHealthCheck>("proxy");

// The Options Validation Failure Is Caught Here And Reported As A Clean Message, Matching How The Configuration-Load Path Above Reports Problems Rather Than Surfacing As A Host Startup Crash
try
{
    // Disposed Last, Once Everything Has Ended
    await using WebApplication application = builder.Build();

    // Trigger The Configured Options Validation Before The Host Starts, So A Configuration Problem Is Reported By The Handler Below Instead Of Being Logged As A Host Startup Failure With A Stack Trace
    _ = application.Services.GetRequiredService<IOptions<MatchServerManagerOptions>>().Value;
    _ = application.Services.GetRequiredService<IOptions<CDNOptions>>().Value;

    // COMPEL Waits For The Master Server Before Launching, Since Its Match Servers Cannot Register Or Authenticate Without It
    // This Runs After The Options Validation, Which Guarantees The Setting Forms A Valid Address
    using HttpClient masterServerClient = new () { Timeout = TimeSpan.FromSeconds(5) };

    // Linux Can Deliver One Signal Twice, With Both Handlers Running At Once, So Whatever A Stop Handler Does Once Is Guarded By A Flag
    // The Wait And The Host Have One Each, So A Handler Of The Wait That Runs Late Cannot Swallow A Stop Of The Host
    int waitStopRequested = 0;
    int hostStopRequested = 0;

    // Never Disposed, Since A Handler Dispatched Before Its Registration Ended Can Still Run Afterwards
    CancellationTokenSource waitCancellation = new ();

    void CancelWait(PosixSignalContext context)
    {
        context.Cancel = true;

        if (Interlocked.Exchange(ref waitStopRequested, 1) is 0)
            waitCancellation.Cancel();
    }

    // The Stop Signals Cancel The Wait Here; The Registrations End Only Once The Host Has Started, Since The Host Registers Its Own Stop Signals As It Starts, So No Moment Is Left Without A Handler
    // A Stop Heard During The Wait Keeps Them Until COMPEL Has Ended, So A Second Stop, Such As The One The Uptime Sentry Service Passes On, Cannot End It First; After The Wait, The Host's Own Handlers Guard Against A Second Stop
    PosixSignalRegistration[] waitRegistrations =
    [
        PosixSignalRegistration.Create(PosixSignal.SIGINT, CancelWait),
        PosixSignalRegistration.Create(PosixSignal.SIGQUIT, CancelWait),
        PosixSignalRegistration.Create(PosixSignal.SIGTERM, CancelWait),
        PosixSignalRegistration.Create(PosixSignal.SIGHUP, CancelWait)
    ];

    bool masterServerReachable = await MasterServerProbe.WaitUntilReachable(masterServerClient, configuration.MasterServer.Value, Task.Delay, (attempt, delay) =>
    {
        logger.Log(LogCategory.Initialise, $@"The Master Server At ""{MasterServerProbe.HealthAddress(configuration.MasterServer.Value)}"" Is Not Reachable Yet; Trying Again In {delay.TotalSeconds} Second(s)");

        if (attempt is 0)
            logger.Log(LogCategory.Initialise, @"COMPEL Waits Until It Answers; Check ""MasterServer"" If It Should Already Be Running");
    },
    reason => logger.Log(LogCategory.Initialise, $@"No Secure Connection To The Master Server Could Be Made; If Its Certificate Was Refused, It Must Be Valid, Come From A Public Authority, And Name The Address In ""MasterServer""; The Reason Is: {reason}"),
    waitCancellation.Token);

    if (masterServerReachable is false || Volatile.Read(ref waitStopRequested) is not 0)
    {
        singleInstanceGuard.Dispose();

        logger.Log(LogCategory.Initialise, "COMPEL Stopped While Waiting For The Master Server");

        return ExitCodes.DeliberateEnd;
    }

    logger.Log(LogCategory.Initialise, $@"Master Server ""{configuration.MasterServer.Value}"" Is Reachable");

    application.MapHealthChecks("/health");
    application.MapHealthChecks("/alive", new HealthCheckOptions { Predicate = registration => registration.Tags.Contains("live") });

    application.MapManagementInterfaceEndpoints();

    // Resolved Before The Host Starts, So The End After Its Stop Can Tell A Stop From A Fault
    MatchServerManagerSupervisor supervisor = application.Services.GetRequiredService<MatchServerManagerSupervisor>();
    BackgroundService[] backgroundServices = [.. application.Services.GetServices<IHostedService>().OfType<BackgroundService>()];

    // A Closed Window Or Terminal Stops COMPEL As The Host's Own Stop Signals Do; Like Theirs, This Registration Lasts Until Everything Has Ended
    using PosixSignalRegistration hostHangUp = PosixSignalRegistration.Create(PosixSignal.SIGHUP, context =>
    {
        context.Cancel = true;

        if (Interlocked.Exchange(ref hostStopRequested, 1) is 0)
            application.Lifetime.StopApplication();
    });

    await application.StartAsync();

    foreach (PosixSignalRegistration registration in waitRegistrations)
        registration.Dispose();

    // A Stop Signal That Lands After The Last Request Succeeded Still Counts, So The Flag Is Read Again Once The Registrations Have Ended, And The Host, Which Has Started By Now, Is Stopped
    if (Volatile.Read(ref waitStopRequested) is not 0)
        application.Lifetime.StopApplication();

    // The Host's Stop Throws The Exception Of A Hosted Service That Faulted, Which The Handlers Below Would Take For A Start-Up Failure, So The Wait Has A Handler Of Its Own
    bool waitThrew = false;

    try
    {
        await application.WaitForShutdownAsync();
    }

    catch (Exception exception)
    {
        waitThrew = true;

        logger.Log(LogCategory.Host, $"The Host Failed While Stopping :: {exception.GetType().Name} :: {exception.Message}");
    }

    // After A Fault, The Match Server Manager And Its Match Servers Keep Running, As After Any Crash
    if (HostEnd.EndsEverything(waitThrew, backgroundServices.Any(service => service.ExecuteTask is { IsFaulted: true })))
    {
        await supervisor.EndEverything();

        // Released Only Once Everything Has Ended; A Crash Or A Forced Kill Still Releases The Underlying File Handle At The Operating-System Level
        singleInstanceGuard.Dispose();

        return ExitCodes.DeliberateEnd;
    }

    else
    {
        logger.Log(LogCategory.Host, "COMPEL Is Ending After A Failure And Leaves The Match Server Manager And Its Match Servers Running");

        // Not The Deliberate End, So The Uptime Sentry Service Starts COMPEL Again, Unless It Has Been Told To Stop
        return ExitCodes.UnexpectedEnd;
    }
}

catch (IOException exception)
{
    singleInstanceGuard.Dispose();

    // Kestrel Surfaces A Failure To Bind The Management Interface Port (For Example When It Is Already In Use) As An "IOException" During Startup; It Is Reported Cleanly Here Rather Than As An Unhandled Stack Trace
    logger.Log(LogCategory.Control, $"COMPEL Could Not Start Its HTTP Management Interface On Port {configuration.ManagementInterfacePort.Value}: {exception.Message}");
    logger.Log(LogCategory.Control, @"Ensure The Port Is Free Or Change ""ManagementInterfacePort"", Then Start COMPEL Again");

    return ExitCodes.DeliberateEnd;
}

catch (OptionsValidationException exception)
{
    singleInstanceGuard.Dispose();

    logger.Log(LogCategory.Initialise, "The COMPEL Configuration Is Invalid:");

    foreach (string failure in exception.Failures)
        logger.Log(LogCategory.Initialise, $"    - {failure}");

    logger.Log(LogCategory.Initialise, $@"Fix ""{ConfigurationLoader.ResolvePath()}"" And Start COMPEL Again");

    return ExitCodes.DeliberateEnd;
}
