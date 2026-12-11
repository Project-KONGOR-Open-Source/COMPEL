namespace COMPEL.Services.Supervision;

/// <summary>
///     Keeps the console log of a match server manager that ended unexpectedly, or that a COMPEL restarted after its own crash ended, which the engine would otherwise overwrite when the next manager starts.
/// </summary>
public static class CrashedManagerLog
{
    private const string LogFileName = "console.log";

    private const string KeptLogPrefix = "console-crashed-";

    private const string KeptLogExtension = ".log";

    /// <summary>
    ///     The number of kept logs that remain, as COMPEL relaunches a match server manager that keeps failing.
    /// </summary>
    public const int KeptLogLimit = 10;

    /// <summary>
    ///     Renames the console log in the match server manager's directory to a name holding the time at which COMPEL saw the exit, and deletes the oldest kept logs beyond <see cref="KeptLogLimit"/>.
    ///     Never throws, as keeping the log must not stop the relaunch.
    /// </summary>
    public static void Keep(string managerDirectory, DateTime exitedAtUTC, ILogger logger)
    {
        try
        {
            string logPath = Path.Combine(managerDirectory, LogFileName);

            if (File.Exists(logPath) is false)
                return;

            string keptName = $"{KeptLogPrefix}{exitedAtUTC.ToUniversalTime():yyyy-MM-dd-HH-mm-ss-fff}{KeptLogExtension}";

            File.Move(logPath, Path.Combine(managerDirectory, keptName));

            logger.LogInformation("Kept The Crashed Match Server Manager's Console Log As {FileName}", keptName);
        }

        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could Not Keep The Crashed Match Server Manager's Console Log In {Directory}", managerDirectory);
        }

        RemoveOldest(managerDirectory, logger);
    }

    private static void RemoveOldest(string managerDirectory, ILogger logger)
    {
        string[] keptLogs;

        try
        {
            // The Time In The Name Sorts In Order, So The Oldest Come First
            keptLogs = Directory.GetFiles(managerDirectory, $"{KeptLogPrefix}*{KeptLogExtension}");
            Array.Sort(keptLogs, StringComparer.Ordinal);
        }

        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could Not List The Kept Match Server Manager Console Logs In {Directory}", managerDirectory);
            return;
        }

        foreach (string keptLog in keptLogs.Take(Math.Max(0, keptLogs.Length - KeptLogLimit)))
        {
            try { File.Delete(keptLog); }
            catch (Exception exception) { logger.LogWarning(exception, "Could Not Delete The Old Kept Console Log {FileName}", Path.GetFileName(keptLog)); }
        }
    }
}
