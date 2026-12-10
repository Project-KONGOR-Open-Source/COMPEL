using System.Diagnostics;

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

        File.Copy(standIn, Path.Combine(thisInstallation, executableName));
        File.Copy(standIn, Path.Combine(otherInstallation, executableName));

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

            Directory.Delete(scratch, recursive: true);
        }
    }
}
