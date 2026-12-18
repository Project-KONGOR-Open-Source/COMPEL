namespace COMPEL.Tests.Utilities;

/// <summary>
///     Verifies the lock detector against the one process whose locks the test controls: itself.
///     On Linux it also verifies that a descriptor closed while a process's descriptors are read hides none of the others.
/// </summary>
public sealed class FileLockDetectorTests
{
    [Test]
    public async Task The_Current_Process_Is_Reported_When_It_Holds_A_File_Open()
    {
        string path = Path.Combine(Path.GetTempPath(), $"compel-lock-{Guid.NewGuid():N}.bin");

        try
        {
            using (FileStream stream = new (path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                List<FileLockingProcess> lockingProcesses = FileLockDetector.GetLockingProcesses(path);

                await Assert.That(lockingProcesses.Select(lockingProcess => lockingProcess.ProcessID).Contains(Environment.ProcessId)).IsTrue();
            }
        }

        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    [ExcludeOn(OS.Windows)]
    public async Task A_Descriptor_Closed_During_The_Walk_Does_Not_Hide_Those_After_It()
    {
        string directory = Directory.CreateTempSubdirectory("compel-descriptors-").FullName;
        string path = Path.Combine(Path.GetTempPath(), $"compel-lock-{Guid.NewGuid():N}.bin");

        try
        {
            File.CreateSymbolicLink(Path.Combine(directory, "4"), path);

            // The First Was Listed, Then Closed Before It Was Read
            string[] fileDescriptors = [Path.Combine(directory, "3"), Path.Combine(directory, "4")];

            await Assert.That(FileLockDetector.HoldsFile(fileDescriptors, path)).IsTrue();
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
