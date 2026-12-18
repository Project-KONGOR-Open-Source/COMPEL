namespace COMPEL.Services.Supervision;

/// <summary>
///     Keeps the console log and the error stream file of a match server manager that ended unexpectedly, or that a COMPEL restarted after its own crash ended, which the engine would otherwise overwrite or empty when the next manager starts.
/// </summary>
public static class CrashedManagerLog
{
    private static readonly KeptFile ConsoleLog = new ("console.log", "console-crashed-", "console-ended-");

    private static readonly KeptFile ErrorStream = new ("error-stream.log", "error-stream-crashed-", "error-stream-ended-");

    private const string KeptLogExtension = ".log";

    /// <summary>
    ///     The number of kept copies of each file under each name that remain, as COMPEL relaunches a match server manager that keeps failing.
    /// </summary>
    public const int KeptLogLimit = 10;

    /// <summary>
    ///     Renames the console log in the match server manager's directory, and copies its error stream file, to names holding the time at which COMPEL saw the exit, and deletes the oldest kept copies of each beyond <see cref="KeptLogLimit"/>.
    ///     The names say "ended" when the match server manager exited with code 0, and "crashed" when it exited with any other code, or with one that is not known.
    ///     The error stream file stays in place, because surviving match servers keep writing to it after the next manager empties it.
    ///     Never throws, as keeping the files must not stop the relaunch.
    /// </summary>
    public static void Keep(string managerDirectory, DateTime exitedAtUTC, ILogger logger, int? exitCode)
    {
        Keep(managerDirectory, ConsoleLog, exitedAtUTC, false, exitCode, logger);

        Keep(managerDirectory, ErrorStream, exitedAtUTC, true, exitCode, logger);
    }

    /// <summary>
    ///     Copies the error stream file again to the name <see cref="Keep(string, DateTime, ILogger, int?)"/> gave its copy, replacing that copy, just before the next match server manager empties the file, so that the copy also holds what surviving match servers wrote to it until then.
    ///     Never throws, as keeping the file must not stop the launch.
    /// </summary>
    public static void KeepErrorStreamAgain(string managerDirectory, DateTime exitedAtUTC, ILogger logger, int? exitCode)
        => Keep(managerDirectory, ErrorStream, exitedAtUTC, true, exitCode, logger);

    private static void Keep(string managerDirectory, KeptFile file, DateTime exitedAtUTC, bool inPlace, int? exitCode, ILogger logger)
    {
        // An Exit Code Of 0 Says Nothing Of Why The Match Server Manager Ended, So Only The Names And Lines For Any Other Code Call It Crashed
        bool exitCodeZero = ManagerExit.IsZero(exitCode);

        string keptPrefix = exitCodeZero ? file.EndedPrefix : file.CrashedPrefix;

        try
        {
            string path = Path.Combine(managerDirectory, file.FileName);

            if (File.Exists(path) is false)
                return;

            string keptName = $"{keptPrefix}{exitedAtUTC.ToUniversalTime():yyyy-MM-dd-HH-mm-ss-fff}{KeptLogExtension}";

            if (inPlace)
                File.Copy(path, Path.Combine(managerDirectory, keptName), overwrite: true);

            else
                File.Move(path, Path.Combine(managerDirectory, keptName));

            if (exitCodeZero)
                logger.LogInformation("Kept The Match Server Manager's {FileName} As {KeptName}", file.FileName, keptName);

            else
                logger.LogInformation("Kept The Crashed Match Server Manager's {FileName} As {KeptName}", file.FileName, keptName);
        }

        catch (Exception exception)
        {
            if (exitCodeZero)
                logger.LogWarning(exception, "Could Not Keep The Match Server Manager's {FileName} In {Directory}", file.FileName, managerDirectory);

            else
                logger.LogWarning(exception, "Could Not Keep The Crashed Match Server Manager's {FileName} In {Directory}", file.FileName, managerDirectory);
        }

        RemoveOldest(managerDirectory, keptPrefix, logger);
    }

    private static void RemoveOldest(string managerDirectory, string keptPrefix, ILogger logger)
    {
        string[] keptFiles;

        try
        {
            // The Time In The Name Sorts In Order, So The Oldest Come First
            keptFiles = Directory.GetFiles(managerDirectory, $"{keptPrefix}*{KeptLogExtension}");
            Array.Sort(keptFiles, StringComparer.Ordinal);
        }

        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could Not List The Kept Match Server Manager Files In {Directory}", managerDirectory);
            return;
        }

        foreach (string keptFile in keptFiles.Take(Math.Max(0, keptFiles.Length - KeptLogLimit)))
        {
            try { File.Delete(keptFile); }
            catch (Exception exception) { logger.LogWarning(exception, "Could Not Delete The Old Kept File {FileName}", Path.GetFileName(keptFile)); }
        }
    }

    private sealed record KeptFile(string FileName, string CrashedPrefix, string EndedPrefix);
}
