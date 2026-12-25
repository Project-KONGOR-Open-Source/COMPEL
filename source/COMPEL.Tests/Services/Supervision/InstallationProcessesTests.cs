namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Verifies that the installation's processes are told apart from those of another installation by their executable's path.
/// </summary>
public sealed class InstallationProcessesTests
{
    [Test]
    public async Task Only_Processes_Of_This_Installations_Executable_Are_Listed()
    {
        string scratch = Directory.CreateTempSubdirectory("installation-processes-").FullName;
        string executableName = HeroesOfNewerthExecutable.FileName;
        string standIn = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "ping.exe") : "/usr/bin/bash";
        string standInArguments = OperatingSystem.IsWindows() ? "-n 60 127.0.0.1" : "-c \"sleep 60; true\"";

        string thisInstallation = Path.Combine(scratch, "this");
        string otherInstallation = Path.Combine(scratch, "other");

        Directory.CreateDirectory(thisInstallation);
        Directory.CreateDirectory(otherInstallation);

        StandInPrograms.Copy(standIn, Path.Combine(thisInstallation, executableName));
        StandInPrograms.Copy(standIn, Path.Combine(otherInstallation, executableName));

        using Process thisProcess = Process.Start(new ProcessStartInfo(Path.Combine(thisInstallation, executableName), standInArguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }) ?? throw new InvalidOperationException("The Stand-In Could Not Be Started");
        using Process otherProcess = Process.Start(new ProcessStartInfo(Path.Combine(otherInstallation, executableName), standInArguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }) ?? throw new InvalidOperationException("The Stand-In Could Not Be Started");

        try
        {
            InstallationProcesses processes = new (Path.Combine(thisInstallation, executableName), NullLogger<InstallationProcesses>.Instance);

            // The Process Can Take A Moment To Appear In The Process List
            IReadOnlyList<int> listed = [];

            for (int attempt = 0; attempt < 50 && listed.Count == 0; attempt++)
            {
                listed = processes.List();

                if (listed.Count == 0)
                    await Task.Delay(100);
            }

            using (Assert.Multiple())
            {
                await Assert.That(listed).IsEquivalentTo([thisProcess.Id]);
                await Assert.That(listed.Contains(otherProcess.Id)).IsFalse();
            }

            processes.KillAll();

            await thisProcess.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));

            using (Assert.Multiple())
            {
                await Assert.That(thisProcess.HasExited).IsTrue();
                await Assert.That(otherProcess.HasExited).IsFalse();
            }
        }

        finally
        {
            if (thisProcess.HasExited is false)
                thisProcess.Kill(entireProcessTree: true);

            if (otherProcess.HasExited is false)
                otherProcess.Kill(entireProcessTree: true);

            await thisProcess.WaitForExitAsync();
            await otherProcess.WaitForExitAsync();

            await StandInPrograms.DeleteDirectory(scratch);
        }
    }

    // COMPEL Is Configured With The Path It Launches By, So The Link Is Configured Either Way; Windows Reports The Path A Process Was Started By, And Linux Its Resolved Path
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task An_Installation_Reached_Through_A_Link_Is_Still_Matched(bool launchedThroughTheLink)
    {
        string scratch = Directory.CreateTempSubdirectory("installation-processes-").FullName;
        string executableName = HeroesOfNewerthExecutable.FileName;
        string standIn = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "ping.exe") : "/usr/bin/bash";
        string standInArguments = OperatingSystem.IsWindows() ? "-n 60 127.0.0.1" : "-c \"sleep 60; true\"";

        string installation = Path.Combine(scratch, "installation");
        string link = Path.Combine(scratch, "link");

        Directory.CreateDirectory(installation);

        StandInPrograms.Copy(standIn, Path.Combine(installation, executableName));

        if (OperatingSystem.IsWindows())
        {
            using Process mklink = Process.Start(new ProcessStartInfo("cmd.exe", $@"/c mklink /J ""{link}"" ""{installation}""") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }) ?? throw new InvalidOperationException("The Junction Could Not Be Made");

            await mklink.WaitForExitAsync();

            if (mklink.ExitCode != 0)
                throw new InvalidOperationException($"The Junction Could Not Be Made: \"mklink\" Exited With Code {mklink.ExitCode}");
        }
        else
        {
            Directory.CreateSymbolicLink(link, installation);
        }

        string launchFolder = launchedThroughTheLink ? link : installation;

        using Process process = Process.Start(new ProcessStartInfo(Path.Combine(launchFolder, executableName), standInArguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }) ?? throw new InvalidOperationException("The Stand-In Could Not Be Started");

        try
        {
            InstallationProcesses processes = new (Path.Combine(link, executableName), NullLogger<InstallationProcesses>.Instance);

            IReadOnlyList<int> listed = [];

            for (int attempt = 0; attempt < 50 && listed.Count == 0; attempt++)
            {
                listed = processes.List();

                if (listed.Count == 0)
                    await Task.Delay(100);
            }

            await Assert.That(listed).IsEquivalentTo([process.Id]);
        }

        finally
        {
            if (process.HasExited is false)
                process.Kill(entireProcessTree: true);

            await process.WaitForExitAsync();

            Directory.Delete(link);
            await StandInPrograms.DeleteDirectory(scratch);
        }
    }
}
