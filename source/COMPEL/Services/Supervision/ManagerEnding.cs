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
    ///     Asks the manager to quit and waits for it to exit; kills its process tree if it does not; and always sweeps the installation's processes last.
    /// </summary>
    public static async Task EndEverything(Func<Task<bool>> requestQuit, Func<TimeSpan, bool> waitForExit, Action killTree, Action sweep, ILogger logger)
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

            if (exited is false)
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
}
