namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Makes the programs that tests start in place of Heroes Of Newerth and its prerequisites check.
///     On Linux a child process writes each program, so this process never holds one open for writing: a process that another test starts meanwhile would inherit the open file until it runs its own program, and starting the stand-in in that time fails with "Text file busy".
/// </summary>
internal static class StandInPrograms
{
    /// <summary>
    ///     Copies the program at <paramref name="source"/> to <paramref name="destination"/>.
    /// </summary>
    internal static void Copy(string source, string destination)
    {
        if (OperatingSystem.IsWindows())
            File.Copy(source, destination);

        else
            Run("cp", ["--", source, destination]);
    }

    /// <summary>
    ///     Writes a program made of <paramref name="contents"/> to <paramref name="path"/>.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    internal static void Write(string path, string contents)
        => Run("/bin/sh", ["-c", "printf '%s' \"$1\" > \"$2\"", "sh", contents, path]);

    /// <summary>
    ///     Deletes <paramref name="directory"/> once the programs in it have ended.
    ///     Windows can hold a program's file for a moment after its process has ended, and refuses to delete it until then, so the deletion is repeated until it succeeds.
    /// </summary>
    internal static async Task DeleteDirectory(string directory)
    {
        for (int attempt = 1; Directory.Exists(directory); attempt++)
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }

            catch (UnauthorizedAccessException) when (attempt < 50)
            {
                await Task.Delay(100);
            }
        }
    }

    private static void Run(string program, IEnumerable<string> arguments)
    {
        using Process process = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false }) ?? throw new InvalidOperationException($@"""{program}"" Could Not Be Started");

        process.WaitForExit();

        if (process.ExitCode is not 0)
            throw new IOException($@"""{program}"" Exited With Code {process.ExitCode}");
    }
}
