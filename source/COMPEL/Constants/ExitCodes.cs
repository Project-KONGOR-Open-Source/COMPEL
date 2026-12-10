namespace COMPEL.Constants;

/// <summary>
///     The exit codes by which the uptime sentry service tells COMPEL's deliberate ends from any other.
/// </summary>
public static class ExitCodes
{
    /// <summary>
    ///     Every deliberate end of COMPEL, after which the uptime sentry service ends too.
    ///     Neither ".NET", nor the runtime, nor either operating system gives it for a crash or a kill, so it cannot be mistaken for one.
    /// </summary>
    public const int DeliberateEnd = 64;

    /// <summary>
    ///     A COMPEL whose host's stop threw or one of whose hosted services faulted, which leaves the match server manager and its match servers running, as after any crash.
    /// </summary>
    public const int UnexpectedEnd = 1;

    /// <summary>
    ///     A COMPEL refused by the single-instance lock, since another COMPEL already runs against the installation, after which the uptime sentry service ends without ending any of the installation's processes, which are the other COMPEL's.
    ///     Like the deliberate end, it is never given for a crash or a kill.
    /// </summary>
    public const int InstallationHeldElsewhere = 65;
}
