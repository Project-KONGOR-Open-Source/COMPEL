namespace COMPEL.Tests.Services.Uptime;

/// <summary>
///     Verifies that COMPEL's reports reach the uptime sentry service over the pipe whose handle the service passes in the environment, and that a service that has gone leaves COMPEL running.
///     The tests set a variable of the whole test process, so they never run at the same time.
/// </summary>
public sealed class SentryChannelTests
{
    private static readonly PreviousManager Manager = new (4242, 639_012_345_678_901_234);

    private static readonly string ManagerExecutablePath = Path.Combine(Path.GetTempPath(), "Match Servers", HeroesOfNewerthExecutable.FileName);

    [Test]
    [NotInParallel(SentryChannel.EnvironmentVariable)]
    public async Task A_Reported_Installation_And_Manager_Arrive_Over_The_Pipe()
    {
        using AnonymousPipeServerStream service = new (PipeDirection.In, HandleInheritability.None);

        Environment.SetEnvironmentVariable(SentryChannel.EnvironmentVariable, service.GetClientHandleAsString());

        using SentryChannel channel = SentryChannel.OpenFromEnvironment() ?? throw new InvalidOperationException("The Channel Was Not Opened");

        channel.ReportInstallation(ManagerExecutablePath);
        channel.ReportManager(Manager);

        using StreamReader reader = new (service);

        string installationLine = reader.ReadLine() ?? string.Empty;
        string managerLine = reader.ReadLine() ?? string.Empty;

        using (Assert.Multiple())
        {
            await Assert.That(Environment.GetEnvironmentVariable(SentryChannel.EnvironmentVariable)).IsNull();
            await Assert.That(SentryChannel.ReadInstallation(installationLine)).IsEqualTo(ManagerExecutablePath);
            await Assert.That(SentryChannel.ReadManager(managerLine)).IsEqualTo(Manager);
            await Assert.That(SentryChannel.ReadManager(installationLine)).IsNull();
            await Assert.That(SentryChannel.ReadInstallation(managerLine)).IsNull();
        }
    }

    [Test]
    [NotInParallel(SentryChannel.EnvironmentVariable)]
    public async Task Reports_After_The_Service_Has_Gone_Leave_COMPEL_Running()
    {
        AnonymousPipeServerStream service = new (PipeDirection.In, HandleInheritability.None);

        Environment.SetEnvironmentVariable(SentryChannel.EnvironmentVariable, service.GetClientHandleAsString());

        using SentryChannel channel = SentryChannel.OpenFromEnvironment() ?? throw new InvalidOperationException("The Channel Was Not Opened");

        await service.DisposeAsync();

        await Assert.That(() =>
        {
            channel.ReportInstallation(ManagerExecutablePath);
            channel.ReportManager(Manager);
            channel.ReportManager(Manager);
        }).ThrowsNothing();
    }
}
