namespace COMPEL.Services.Uptime;

/// <summary>
///     COMPEL's end of the anonymous pipe from the uptime sentry service, over which COMPEL reports the installation it holds and each match server manager it launches.
///     The service keeps the last of each, to end the installation's processes at its own end and to hand the match server manager on to a COMPEL it starts again.
/// </summary>
public sealed class SentryChannel : IDisposable
{
    /// <summary>
    ///     The environment variable in which the uptime sentry service passes COMPEL the handle of its end of the pipe.
    /// </summary>
    public const string EnvironmentVariable = "COMPEL_UPTIME_SENTRY_PIPE";

    private const string InstallationLine = "installation ";

    private const string ManagerLine = "manager ";

    private const uint HandleFlagInherit = 1;

    private const int GetDescriptorFlags = 1;

    private const int SetDescriptorFlags = 2;

    private const int CloseOnExecute = 1;

    private readonly Stream pipe;
    private readonly StreamWriter writer;
    private readonly Lock writeLock = new ();

    private SentryChannel(Stream pipe)
    {
        this.pipe = pipe;

        writer = new StreamWriter(pipe) { AutoFlush = true };
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetHandleInformation(SafeHandle handle, uint mask, uint flags);

    [DllImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    private static extern int ControlFile(int descriptor, int command, int argument);

    /// <summary>
    ///     Opens COMPEL's end of the pipe from the handle in <see cref="EnvironmentVariable"/>, keeps that end from being inherited, and removes the variable, so neither the match server manager nor the update script inherits either.
    ///     Returns <see langword="null"/> without the variable, whose absence makes a run of the executable the uptime sentry service itself.
    /// </summary>
    public static SentryChannel? OpenFromEnvironment()
    {
        string? handle = Environment.GetEnvironmentVariable(EnvironmentVariable);

        if (handle is null)
            return null;

        AnonymousPipeClientStream pipe = new (PipeDirection.Out, handle);

        // Left Inheritable, The Pipe Would Stay Open In The Match Server Manager After COMPEL Has Ended
        KeepFromInheritance(pipe.SafePipeHandle);

        Environment.SetEnvironmentVariable(EnvironmentVariable, null);

        return new SentryChannel(pipe);
    }

    /// <summary>
    ///     Reports the installation, by its match server manager's executable path.
    /// </summary>
    public void ReportInstallation(string managerExecutablePath) => Write(InstallationLine + managerExecutablePath);

    /// <summary>
    ///     Reports a match server manager COMPEL has launched, by its process number and its start time.
    /// </summary>
    public void ReportManager(PreviousManager manager) => Write(ManagerLine + manager);

    /// <summary>
    ///     The match server manager's executable path an installation line reports, or <see langword="null"/> for any other line.
    /// </summary>
    internal static string? ReadInstallation(string line)
        => line.StartsWith(InstallationLine, StringComparison.Ordinal) ? line[InstallationLine.Length..] : null;

    /// <summary>
    ///     The match server manager a manager line reports, or <see langword="null"/> for any other line.
    /// </summary>
    internal static PreviousManager? ReadManager(string line)
        => line.StartsWith(ManagerLine, StringComparison.Ordinal) ? PreviousManager.Parse(line[ManagerLine.Length..]) : null;

    // Every Line Is Flushed As It Is Written, So Only The Pipe Is Left To Close
    public void Dispose()
    {
        lock (writeLock)
            pipe.Dispose();
    }

    private void Write(string line)
    {
        lock (writeLock)
        {
            // A Service Killed By Force Leaves COMPEL Running Without It, And The Reports Then Go Nowhere
            try { writer.WriteLine(line); }
            catch (IOException) { }
        }
    }

    private static void KeepFromInheritance(SafeHandle handle)
    {
        bool kept;

        if (OperatingSystem.IsWindows())
        {
            kept = SetHandleInformation(handle, HandleFlagInherit, 0);
        }

        else
        {
            int descriptor = (int) handle.DangerousGetHandle();
            int flags = ControlFile(descriptor, GetDescriptorFlags, 0);

            kept = flags >= 0 && ControlFile(descriptor, SetDescriptorFlags, flags | CloseOnExecute) >= 0;
        }

        if (kept is false)
            throw new IOException($"The Uptime Sentry Service's Pipe Could Not Be Kept From Being Inherited :: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");
    }
}
