namespace COMPEL.Tests.Services.Uptime;

/// <summary>
///     Verifies that COMPEL's reports reach the uptime sentry service over the pipe whose handle the service passes in the environment, that COMPEL's end of it is not inherited by the processes COMPEL starts, and that a service that has gone leaves COMPEL running.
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

        using SentryChannel channel = OpenChannel(service);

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

        using SentryChannel channel = OpenChannel(service);

        await service.DisposeAsync();

        await Assert.That(() =>
        {
            channel.ReportInstallation(ManagerExecutablePath);
            channel.ReportManager(Manager);
            channel.ReportManager(Manager);
        }).ThrowsNothing();
    }

    [Test]
    [NotInParallel(SentryChannel.EnvironmentVariable)]
    public async Task The_Opened_Pipe_Is_Not_Inherited_By_The_Processes_COMPEL_Starts()
    {
        using AnonymousPipeServerStream service = new (PipeDirection.In, HandleInheritability.Inheritable);

        string handle = service.GetClientHandleAsString();

        Environment.SetEnvironmentVariable(SentryChannel.EnvironmentVariable, handle);

        bool inheritableBeforeOpening = IsInheritable(handle);

        using SentryChannel channel = OpenChannel(service);

        using (Assert.Multiple())
        {
            await Assert.That(inheritableBeforeOpening).IsTrue();
            await Assert.That(IsInheritable(handle)).IsFalse();
        }
    }

    private const uint HandleFlagInherit = 1;

    private const int GetDescriptorFlags = 1;

    private const int CloseOnExecute = 1;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetHandleInformation(nint handle, out uint flags);

    [DllImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    private static extern int ControlFile(int descriptor, int command, int argument);

    // The Channel Owns The Client End Once It Has Opened It, So The Pipe Gives It Up, Or Its Disposal Would Close A Handle The Channel Closes Too
    private static SentryChannel OpenChannel(AnonymousPipeServerStream service)
    {
        SentryChannel channel = SentryChannel.OpenFromEnvironment() ?? throw new InvalidOperationException("The Channel Was Not Opened");

        service.ClientSafePipeHandle.SetHandleAsInvalid();

        return channel;
    }

    // Reads The Flag By Which Each System Decides Whether A Process Started Afterwards Gets A Copy Of The Handle
    private static bool IsInheritable(string handle)
    {
        if (OperatingSystem.IsWindows())
        {
            if (GetHandleInformation(nint.Parse(handle), out uint flags) is false)
                throw new IOException($"The Handle's Flags Could Not Be Read :: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");

            return (flags & HandleFlagInherit) is not 0;
        }

        int descriptorFlags = ControlFile(int.Parse(handle), GetDescriptorFlags, 0);

        if (descriptorFlags is -1)
            throw new IOException($"The Descriptor's Flags Could Not Be Read :: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");

        return (descriptorFlags & CloseOnExecute) is 0;
    }
}
