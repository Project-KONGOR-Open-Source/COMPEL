namespace COMPEL.Services.Uptime;

/// <summary>
///     What the uptime sentry service does once COMPEL has ended.
/// </summary>
internal enum SentryOutcome
{
    End,
    Restart
}

/// <summary>
///     Decides whether the uptime sentry service starts COMPEL again once it has ended, how long it waits before it does, and whether it ends the installation's processes as it ends itself.
/// </summary>
internal static class SentryDecision
{
    private static readonly TimeSpan ShortestDelay = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan LongestDelay = TimeSpan.FromSeconds(60);

    // A COMPEL That Ran At Least This Long Did Not Fail At Its Start, So The Delay Begins Again From The Shortest
    private static readonly TimeSpan LongRun = TimeSpan.FromSeconds(60);

    /// <summary>
    ///     Ends the service after COMPEL's deliberate end, after a start refused because another COMPEL holds the installation, and once the service has been told to stop, whatever COMPEL's exit code.
    ///     Otherwise starts COMPEL again: first after the shortest delay, then after twice the previous delay each time COMPEL ended soon after its start, up to the longest delay, and after the shortest delay again once COMPEL ran long.
    ///     A <paramref name="previousDelay"/> of zero means COMPEL has not been started again yet.
    ///     An <paramref name="exitCode"/> of NULL means COMPEL could not be started, which counts as an end soon after its start.
    /// </summary>
    public static (SentryOutcome Outcome, TimeSpan Delay) Decide(int? exitCode, bool toldToStop, TimeSpan ranFor, TimeSpan previousDelay)
    {
        if (toldToStop || exitCode is ExitCodes.DeliberateEnd or ExitCodes.InstallationHeldElsewhere)
            return (SentryOutcome.End, TimeSpan.Zero);

        if (previousDelay == TimeSpan.Zero || ranFor >= LongRun)
            return (SentryOutcome.Restart, ShortestDelay);

        TimeSpan doubled = previousDelay * 2;

        return (SentryOutcome.Restart, doubled < LongestDelay ? doubled : LongestDelay);
    }

    /// <summary>
    ///     Whether the service, as it ends, ends the processes of the installation COMPEL last reported, given the exit code of the COMPEL that ended last.
    ///     It never does after a start refused because another COMPEL holds the installation, whose processes are then that other COMPEL's, even once the service has been told to stop.
    /// </summary>
    public static bool SweepsAfter(int exitCode) => exitCode is not ExitCodes.InstallationHeldElsewhere;
}
