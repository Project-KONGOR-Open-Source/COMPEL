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
    ///     Asks the manager to quit and, once it has answered, waits for it to exit, for as long as it takes, since it exits only once its match servers have; kills its process tree if it does not answer, since only a frozen manager never does; and always sweeps the installation's processes last.
    /// </summary>
    public static async Task EndEverything(Func<Task<bool>> requestQuit, Func<Task<int>> waitForExit, Action killTree, Action sweep, ILogger logger)
    {
        try
        {
            bool exited = false;

            try
            {
                if (await requestQuit().ConfigureAwait(false))
                {
                    logger.LogInformation("The Match Server Manager Answered That It Is Ending; Waiting For It To Exit");

                    int exitCode = await waitForExit().ConfigureAwait(false);

                    exited = true;

                    if (exitCode is not 0)
                        logger.LogWarning("The Match Server Manager Failed While Ending With Exit Code {ExitCode}; The Sweep Ends What It Left", exitCode);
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
