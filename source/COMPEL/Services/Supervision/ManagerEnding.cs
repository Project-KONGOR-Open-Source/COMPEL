namespace COMPEL.Services.Supervision;

/// <summary>
///     Ends the match server manager and everything of its installation in the order that lets the manager end its own servers first.
/// </summary>
internal static class ManagerEnding
{
    /// <summary>
    ///     How long the greeting and the reply to the request to quit may take together.
    /// </summary>
    public static readonly TimeSpan QuitLimit = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     How long the manager may take to exit once it has answered that it is ending.
    /// </summary>
    public static readonly TimeSpan ExitLimit = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     How long the match servers may take to finish their own shutdown once the manager has exited.
    ///     It stays within the Uptime Sentry Service's wait after a hang-up, so that COMPEL finishes its own end, this wait included, before the service ends what is left.
    /// </summary>
    public static readonly TimeSpan MatchServerExitLimit = TimeSpan.FromSeconds(2);

    /// <summary>
    ///     How often the installation's processes are looked for while the match servers finish their own shutdown.
    /// </summary>
    public static readonly TimeSpan MatchServerCheckInterval = TimeSpan.FromMilliseconds(50);

    /// <summary>
    ///     Asks the manager to quit and waits for it to exit, then gives its match servers a short time to finish their own shutdown; kills its process tree if it does not exit; and always sweeps the installation's processes last.
    /// </summary>
    public static async Task EndEverything(Func<Task<bool>> requestQuit, Func<TimeSpan, bool> waitForExit, Action killTree, Func<bool> matchServersRun, Action sweep, TimeProvider timeProvider, ILogger logger)
    {
        try
        {
            bool exited = false;

            try
            {
                if (await requestQuit().ConfigureAwait(false))
                {
                    logger.LogInformation("The Match Server Manager Answered That It Is Ending; Waiting For It To Exit");

                    exited = waitForExit(ExitLimit);

                    if (exited is false)
                        logger.LogWarning("The Match Server Manager Did Not Exit Within {Limit} Seconds", ExitLimit.TotalSeconds);
                }
                else
                {
                    logger.LogWarning("The Match Server Manager Did Not Answer The Request To Quit");
                }
            }

            catch (Exception exception)
            {
                logger.LogWarning(exception, "Asking The Match Server Manager To Quit Or Waiting For It Failed");
            }

            if (exited)
            {
                logger.LogInformation("The Match Server Manager Has Exited; Waiting For Its Match Servers To Exit");

                if (await WaitForMatchServers(matchServersRun, timeProvider).ConfigureAwait(false) is false)
                    logger.LogWarning("The Match Servers Did Not Exit Within {Limit} Seconds", MatchServerExitLimit.TotalSeconds);
            }
            else
            {
                logger.LogInformation("Killing The Match Server Manager's Process Tree");

                killTree();
            }
        }

        finally
        {
            logger.LogInformation("Sweeping The Installation's Processes");

            sweep();
        }
    }

    // The Manager Exits As Soon As It Has Told Its Match Servers To Shut Down, So They Are Given Until The Limit To Finish, And The Wait Ends As Soon As None Is Left
    private static async Task<bool> WaitForMatchServers(Func<bool> matchServersRun, TimeProvider timeProvider)
    {
        long start = timeProvider.GetTimestamp();

        while (matchServersRun())
        {
            TimeSpan remaining = MatchServerExitLimit - timeProvider.GetElapsedTime(start);

            if (remaining <= TimeSpan.Zero)
                return false;

            await Task.Delay(remaining < MatchServerCheckInterval ? remaining : MatchServerCheckInterval, timeProvider).ConfigureAwait(false);
        }

        return true;
    }
}
