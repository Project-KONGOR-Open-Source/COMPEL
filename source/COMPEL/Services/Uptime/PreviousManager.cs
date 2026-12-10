namespace COMPEL.Services.Uptime;

/// <summary>
///     The match server manager a COMPEL that ended unexpectedly left running, named by its process number and its start time.
/// </summary>
public sealed record PreviousManager(int ProcessID, long StartTime)
{
    /// <summary>
    ///     The environment variable in which the uptime sentry service hands a previous match server manager on to the COMPEL it starts again.
    /// </summary>
    public const string EnvironmentVariable = "COMPEL_PREVIOUS_MANAGER";

    /// <summary>
    ///     Reads a previous match server manager from its process number and its start time, separated by one space.
    ///     Returns <see langword="null"/> for anything else.
    /// </summary>
    public static PreviousManager? Parse(string? value)
    {
        string[] parts = value?.Split(' ') ?? [];

        if (parts.Length is not 2)
            return null;

        if (int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int processID) is false || processID is 0)
            return null;

        if (long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long startTime) is false)
            return null;

        return new PreviousManager(processID, startTime);
    }

    /// <summary>
    ///     The process number and the start time, separated by one space, as <see cref="Parse"/> reads them.
    /// </summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{ProcessID} {StartTime}");

    /// <summary>
    ///     Kills the one process, and only when it still runs with the start time it was named with.
    ///     Returns <see langword="true"/> when it was killed.
    /// </summary>
    public bool EndIfStillRunning(Func<int, long?> startTimeOf, Action<int> kill)
    {
        if (startTimeOf(ProcessID) != StartTime)
            return false;

        kill(ProcessID);

        return true;
    }
}
