using COMPEL.Tests.Services.Supervision;

namespace COMPEL.Tests.Services.Updates;

/// <summary>
///     Verifies that the check for a newer COMPEL leaves the installation alone while any of its processes runs.
/// </summary>
public sealed class UpdateGateTests
{
    [Test]
    public async Task Running_Match_Servers_Skip_The_Update_Check()
    {
        string scratch = Directory.CreateTempSubdirectory("update-gate-").FullName;
        string logFilePath = Path.Combine(scratch, DeploymentManifest.LogFileName);

        try
        {
            Logger logger = new (logFilePath);

            if (SingleInstanceGuard.TryAcquire(Path.Combine(scratch, DeploymentManifest.LockFileName), out SingleInstanceGuard singleInstanceGuard) is false)
                throw new InvalidOperationException("The Lock Could Not Be Taken");

            using (singleInstanceGuard)
                await UpdateGate.CheckForUpdates(logger, singleInstanceGuard, new FixedInstallationProcesses(4242));

            string log = await File.ReadAllTextAsync(logFilePath);

            using (Assert.Multiple())
            {
                await Assert.That(log).Contains("Update Check Skipped (Match Servers Running)");

                // The Releases Repository Is Never Asked
                await Assert.That(log).DoesNotContain("Checking For Updates");
            }
        }

        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }
}
