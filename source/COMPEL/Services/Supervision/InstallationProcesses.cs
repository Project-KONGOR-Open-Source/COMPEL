namespace COMPEL.Services.Supervision;

/// <summary>
///     Finds and ends the processes that run this installation's executable.
/// </summary>
public interface IInstallationProcesses
{
    /// <summary>
    ///     Every running "hon" process whose executable is this installation's.
    /// </summary>
    IReadOnlyList<int> List();

    /// <summary>
    ///     Ends every process <see cref="List"/> finds, each with its process tree.
    /// </summary>
    void KillAll();
}

public sealed class InstallationProcesses : IInstallationProcesses
{
    private readonly string executablePath;
    private string? canonicalExecutablePath;
    private readonly ILogger<InstallationProcesses> logger;

    public InstallationProcesses(DistributionSynchronisationService distribution, ILogger<InstallationProcesses> logger) : this(distribution.ManagerExecutablePath, logger)
    {
    }

    public InstallationProcesses(string executablePath, ILogger<InstallationProcesses> logger)
    {
        this.executablePath = executablePath;
        this.logger = logger;
    }

    public IReadOnlyList<int> List()
    {
        List<int> processIDs = [];

        Visit(process => processIDs.Add(process.Id));

        return processIDs;
    }

    public void KillAll()
        => Visit(process =>
        {
            logger.LogWarning("Killing A Match Server Process (Process {ProcessID}) Of This Installation", process.Id);

            process.Kill(entireProcessTree: true);
        });

    // A Process's Executable Path Has Its Links Resolved, Which Is Why The Installation's Folder Is Canonicalised The Same Way; It Is Worked Out Once It Succeeds, Because The Folder May Not Exist Before Synchronisation, And Until Then The Path As Given Is Compared
    private string ExpectedPath()
    {
        if (canonicalExecutablePath is not null)
            return canonicalExecutablePath;

        try
        {
            string folder = Path.GetDirectoryName(executablePath) ?? throw new IOException($"\"{executablePath}\" Has No Folder");

            canonicalExecutablePath = Path.Combine(InstallationCode.CanonicalFolder(folder), Path.GetFileName(executablePath));

            return canonicalExecutablePath;
        }

        catch (Exception exception)
        {
            logger.LogDebug(exception, "Could Not Canonicalise The Folder Of {Path}; Comparing The Path As Given", executablePath);

            return executablePath;
        }
    }

    private void Visit(Action<Process> action)
    {
        // On Linux ".NET" Resolves The Untruncated Process Name From The Command Line Rather Than From The Kernel's Truncated "comm" Field, So The Full Executable Name Is The Correct Lookup Key On Both Platforms; The Executable-Path Comparison Below Confirms The Process Identity
        string executableName = Path.GetFileNameWithoutExtension(HeroesOfNewerthExecutable.FileName);

        string expectedPath = ExpectedPath();
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        foreach (Process process in Process.GetProcessesByName(executableName))
        {
            try
            {
                string? modulePath = process.MainModule?.FileName;

                if (string.Equals(modulePath, expectedPath, comparison) is false)
                    continue;

                action(process);
            }

            catch (Exception exception)
            {
                logger.LogDebug(exception, "Failed To Inspect Or Kill A Potential Installation Process (Process {ProcessID})", process.Id);
            }

            finally
            {
                process.Dispose();
            }
        }
    }
}
