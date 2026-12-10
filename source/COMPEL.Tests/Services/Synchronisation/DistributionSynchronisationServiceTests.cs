namespace COMPEL.Tests.Services.Synchronisation;

/// <summary>
///     Verifies the placeholder that stands in for the distribution version until it has been resolved from the manifest, the version a skipped synchronisation advertises, and how long a synchronisation counts as in progress.
/// </summary>
public sealed class DistributionSynchronisationServiceTests
{
    private const string ManifestVersion = "5.26.12.10";

    [Test]
    public async Task The_Unresolved_Version_Placeholder_Is_Version_Shaped()
    {
        string placeholder = DistributionSynchronisationService.UnknownDistributionVersion;

        using (Assert.Multiple())
        {
            await Assert.That(placeholder).IsNotEmpty();

            // Consumers Parse The Field By Splitting It On Full Stops, So The Placeholder Carries The Same Four Components A Real Version Does
            await Assert.That(placeholder.Split('.').Length).IsEqualTo(4);
        }
    }

    [Test]
    public async Task The_Unresolved_Version_Placeholder_Is_Not_Mistakable_For_A_Real_Version()
    {
        await Assert.That(Version.TryParse(DistributionSynchronisationService.UnknownDistributionVersion, out _)).IsFalse();
    }

    // The Host Is Deliberately Unreachable: With Synchronisation Disabled The CDN Must Not Be Contacted At All, So Readiness Cannot Depend On It Answering
    [Test]
    public async Task Disabling_Synchronisation_Opens_The_Readiness_Gate_Without_Contacting_The_CDN()
    {
        CDNOptions options = new () { Synchronisation = false, Host = "https://10.255.255.1/" };

        DistributionSynchronisationService service = new (Options.Create(options), new FixedInstallationProcesses(), NullLogger<DistributionSynchronisationService>.Instance);

        using CancellationTokenSource cancellation = new (TimeSpan.FromSeconds(10));

        await service.StartAsync(cancellation.Token);

        await service.WaitUntilReady(cancellation.Token);

        using (Assert.Multiple())
        {
            await Assert.That(service.SynchronisationState).IsEqualTo("Disabled");

            // Still The Placeholder, Which Is Only Possible If No Manifest Was Fetched
            await Assert.That(service.DistributionVersion).IsEqualTo(DistributionSynchronisationService.UnknownDistributionVersion);
        }

        await service.StopAsync(CancellationToken.None);
    }

    // A Test Build Is A Development Build, Whose Start-Up Never Synchronises, So The Start-Up Synchronisation Of A Host That Synchronises Is Run Directly
    // The Host Is Deliberately Unreachable, So Readiness Cannot Depend On It Answering
    [Test]
    public async Task Running_Match_Servers_Skip_The_Start_Up_Synchronisation_And_Open_The_Readiness_Gate()
    {
        CDNOptions options = new () { Host = "https://10.255.255.1/" };

        DistributionSynchronisationService service = new (Options.Create(options), new FixedInstallationProcesses(4242), NullLogger<DistributionSynchronisationService>.Instance);

        using CancellationTokenSource stopping = new ();
        using CancellationTokenSource cancellation = new (TimeSpan.FromSeconds(10));

        Task startUp = service.SynchroniseAtStartUp(stopping.Token);

        try
        {
            await service.WaitUntilReady(cancellation.Token);

            await Assert.That(service.SynchronisationState).IsEqualTo("Skipped (Match Servers Running)");
        }

        finally
        {
            stopping.Cancel();

            await startUp;
        }
    }

    [Test]
    public async Task A_Skipped_Synchronisation_Advertises_The_Version_When_The_Manager_Matches()
    {
        string installation = Directory.CreateTempSubdirectory("skipped-synchronisation-").FullName;

        try
        {
            byte[] runningBuild = Encoding.UTF8.GetBytes("The Build That Runs");

            await File.WriteAllBytesAsync(Path.Combine(installation, HeroesOfNewerthExecutable.FileName), runningBuild);

            DistributionSynchronisationService service = RunningInstallation(installation);

            await service.ResolveVersionOfTheRunningBuild(cancellationToken => Task.FromResult(ManifestListing(runningBuild)), (duration, cancellationToken) => Task.CompletedTask, CancellationToken.None);

            await Assert.That(service.DistributionVersion).IsEqualTo(ManifestVersion);
        }

        finally
        {
            Directory.Delete(installation, recursive: true);
        }
    }

    [Test]
    public async Task A_Skipped_Synchronisation_Advertises_No_Version_When_The_Manager_Differs()
    {
        string installation = Directory.CreateTempSubdirectory("skipped-synchronisation-").FullName;

        try
        {
            await File.WriteAllBytesAsync(Path.Combine(installation, HeroesOfNewerthExecutable.FileName), Encoding.UTF8.GetBytes("The Build That Runs"));

            DistributionSynchronisationService service = RunningInstallation(installation);

            int fetches = 0;
            List<TimeSpan> delays = [];

            // An Update Is Waiting On The CDN
            await service.ResolveVersionOfTheRunningBuild(cancellationToken =>
            {
                fetches++;

                return Task.FromResult(ManifestListing(Encoding.UTF8.GetBytes("A Newer Build")));
            }, (duration, cancellationToken) =>
            {
                delays.Add(duration);

                return Task.CompletedTask;
            }, CancellationToken.None);

            using (Assert.Multiple())
            {
                await Assert.That(service.DistributionVersion).IsEqualTo(DistributionSynchronisationService.UnknownDistributionVersion);

                // An Answer From The CDN Settles It, So Nothing Is Retried
                await Assert.That(fetches).IsEqualTo(1);
                await Assert.That(delays.Count).IsEqualTo(0);
            }
        }

        finally
        {
            Directory.Delete(installation, recursive: true);
        }
    }

    [Test]
    public async Task A_Skipped_Synchronisation_Retries_The_Version_Until_The_CDN_Answers()
    {
        string installation = Directory.CreateTempSubdirectory("skipped-synchronisation-").FullName;

        try
        {
            byte[] runningBuild = Encoding.UTF8.GetBytes("The Build That Runs");

            await File.WriteAllBytesAsync(Path.Combine(installation, HeroesOfNewerthExecutable.FileName), runningBuild);

            DistributionSynchronisationService service = RunningInstallation(installation);

            int fetches = 0;
            List<TimeSpan> delays = [];

            await service.ResolveVersionOfTheRunningBuild(cancellationToken =>
            {
                fetches++;

                return fetches is 1 ? Task.FromException<Manifest>(new HttpRequestException("The CDN Is Unreachable")) : Task.FromResult(ManifestListing(runningBuild));
            }, (duration, cancellationToken) =>
            {
                delays.Add(duration);

                return Task.CompletedTask;
            }, CancellationToken.None);

            using (Assert.Multiple())
            {
                await Assert.That(service.DistributionVersion).IsEqualTo(ManifestVersion);
                await Assert.That(fetches).IsEqualTo(2);
                await Assert.That(string.Join(",", delays)).IsEqualTo(TimeSpan.FromMinutes(1).ToString());
            }
        }

        finally
        {
            Directory.Delete(installation, recursive: true);
        }
    }

    [Test]
    public async Task The_Fallback_After_A_Failed_Synchronisation_Advertises_No_Version_When_The_Manager_Differs()
    {
        string installation = Directory.CreateTempSubdirectory("failed-synchronisation-").FullName;

        try
        {
            await File.WriteAllBytesAsync(Path.Combine(installation, HeroesOfNewerthExecutable.FileName), Encoding.UTF8.GetBytes("The Accepted Local Build"));

            DistributionSynchronisationService service = RunningInstallation(installation);

            using CancellationTokenSource stopping = new ();

            int fetches = 0;
            List<TimeSpan> delays = [];

            // The CDN Answers Again With A Newer Build Than The Local Distribution That Was Accepted
            await service.RecoverDistributionVersion(cancellationToken =>
            {
                fetches++;

                return Task.FromResult(ManifestListing(Encoding.UTF8.GetBytes("A Newer Build")));
            }, (duration, cancellationToken) =>
            {
                delays.Add(duration);

                // A Recovery That Kept Retrying After The CDN Answered Is Stopped Here, And Fails On The Counts Below
                if (delays.Count > 1)
                    stopping.Cancel();

                return stopping.IsCancellationRequested ? Task.FromCanceled(stopping.Token) : Task.CompletedTask;
            }, stopping.Token);

            using (Assert.Multiple())
            {
                await Assert.That(service.DistributionVersion).IsEqualTo(DistributionSynchronisationService.UnknownDistributionVersion);
                await Assert.That(fetches).IsEqualTo(1);
                await Assert.That(delays.Count).IsEqualTo(1);
            }
        }

        finally
        {
            Directory.Delete(installation, recursive: true);
        }
    }

    [Test]
    public async Task A_Begun_Synchronisation_Holds_The_Flag_Until_It_Ends_Even_When_It_Fails()
    {
        DistributionSynchronisationService service = new (Options.Create(new CDNOptions()), new FixedInstallationProcesses(), NullLogger<DistributionSynchronisationService>.Instance);

        TaskCompletionSource synchronisation = new (TaskCreationOptions.RunContinuationsAsynchronously);

        service.BeginSynchronising(cancellationToken => synchronisation.Task, CancellationToken.None);

        // Raised Before The Call Returns, So A Launch Already Sees It When "/sync" Answers
        bool raised = service.IsSynchronising;

        synchronisation.SetException(new HttpRequestException("The CDN Is Unreachable"));

        // Lowered In The Background Once The Synchronisation Has Ended
        for (int attempt = 0; attempt < 100 && service.IsSynchronising; attempt++)
            await Task.Delay(50);

        using (Assert.Multiple())
        {
            await Assert.That(raised).IsTrue();
            await Assert.That(service.IsSynchronising).IsFalse();
        }
    }

    private static DistributionSynchronisationService RunningInstallation(string installationDirectory)
        => new (Options.Create(new CDNOptions { InstallationDirectory = installationDirectory }), new FixedInstallationProcesses(4242), NullLogger<DistributionSynchronisationService>.Instance);

    private static Manifest ManifestListing(byte[] managerExecutable) => new ()
    {
        VersionResources  = ManifestVersion,
        VersionExecutable = ManifestVersion,
        HashAlgorithm     = "SHA-256",
        ExcludeFromSource = [],
        ExcludeFromTarget = [],
        Files             = new Dictionary<string, ManifestEntry>
        {
            [HeroesOfNewerthExecutable.FileName] = new () { Size = managerExecutable.Length, Hash = Convert.ToHexStringLower(SHA256.HashData(managerExecutable)), Executable = true }
        }
    };
}
