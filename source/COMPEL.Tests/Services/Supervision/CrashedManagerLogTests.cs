namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Verifies that the crashed match server manager's console log is kept under the time of the exit, and that the kept logs stay bounded.
/// </summary>
public sealed class CrashedManagerLogTests
{
    private static readonly DateTime ExitedAt = new (2026, 12, 10, 8, 30, 15, 123, DateTimeKind.Utc);

    private static string ScratchDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "COMPEL-CrashedManagerLogTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void RemoveScratchDirectory(string directory)
    {
        try { Directory.Delete(directory, true); }
        catch (IOException) { }
    }

    private static string KeptName(DateTime time) => $"console-crashed-{time:yyyy-MM-dd-HH-mm-ss-fff}.log";

    [Test]
    public async Task The_Crashed_Log_Is_Kept_Under_Its_Time()
    {
        string directory = ScratchDirectory();

        try
        {
            File.WriteAllText(Path.Combine(directory, "console.log"), "crashed lines");

            CrashedManagerLog.Keep(directory, ExitedAt, NullLogger.Instance);

            using (Assert.Multiple())
            {
                await Assert.That(File.Exists(Path.Combine(directory, "console.log"))).IsFalse();
                await Assert.That(File.ReadAllText(Path.Combine(directory, "console-crashed-2026-12-10-08-30-15-123.log"))).IsEqualTo("crashed lines");
            }
        }

        finally { RemoveScratchDirectory(directory); }
    }

    [Test]
    public async Task No_Log_Keeps_Nothing()
    {
        string directory = ScratchDirectory();

        try
        {
            CrashedManagerLog.Keep(directory, ExitedAt, NullLogger.Instance);

            await Assert.That(Directory.GetFileSystemEntries(directory)).IsEmpty();
        }

        finally { RemoveScratchDirectory(directory); }
    }

    [Test]
    public async Task Only_The_Newest_10_Kept_Logs_Remain()
    {
        string directory = ScratchDirectory();

        try
        {
            for (int index = 1; index <= 12; index++)
                File.WriteAllText(Path.Combine(directory, KeptName(ExitedAt.AddHours(-index))), "old");

            File.WriteAllText(Path.Combine(directory, "console.log"), "new");

            CrashedManagerLog.Keep(directory, ExitedAt, NullLogger.Instance);

            string[] remaining = Directory.GetFiles(directory, "console-crashed-*.log").Select(Path.GetFileName).Order().ToArray()!;

            using (Assert.Multiple())
            {
                await Assert.That(remaining.Length).IsEqualTo(10);
                await Assert.That(remaining).Contains(KeptName(ExitedAt));
                await Assert.That(remaining).Contains(KeptName(ExitedAt.AddHours(-9)));
                await Assert.That(remaining).DoesNotContain(KeptName(ExitedAt.AddHours(-10)));
                await Assert.That(remaining).DoesNotContain(KeptName(ExitedAt.AddHours(-12)));
            }
        }

        finally { RemoveScratchDirectory(directory); }
    }

    [Test]
    public async Task Other_Files_Are_Never_Removed()
    {
        string directory = ScratchDirectory();

        try
        {
            string[] others = ["console-crashed.log", "console-crashed-old.txt", "console-2026.log", "notes.log", "console.log.bak"];

            foreach (string other in others)
                File.WriteAllText(Path.Combine(directory, other), "other");

            for (int index = 1; index <= 12; index++)
                File.WriteAllText(Path.Combine(directory, KeptName(ExitedAt.AddHours(-index))), "old");

            File.WriteAllText(Path.Combine(directory, "console.log"), "new");

            CrashedManagerLog.Keep(directory, ExitedAt, NullLogger.Instance);

            using (Assert.Multiple())
            {
                foreach (string other in others)
                    await Assert.That(File.Exists(Path.Combine(directory, other))).IsTrue();
            }
        }

        finally { RemoveScratchDirectory(directory); }
    }

    [Test]
    public async Task A_Rename_That_Fails_Does_Not_Throw()
    {
        string directory = ScratchDirectory();

        try
        {
            string logPath = Path.Combine(directory, "console.log");
            File.WriteAllText(logPath, "held");

            // An Existing Directory Of The Target's Name Makes The Rename Fail On Every Platform, While A Held File Would Only Do So On Windows
            Directory.CreateDirectory(Path.Combine(directory, "console-crashed-2026-12-10-08-30-15-123.log"));

            using FileStream held = new (logPath, FileMode.Open, FileAccess.Read, FileShare.None);

            Exception? thrown = null;

            try { CrashedManagerLog.Keep(directory, ExitedAt, NullLogger.Instance); }
            catch (Exception exception) { thrown = exception; }

            using (Assert.Multiple())
            {
                await Assert.That(thrown).IsNull();
                await Assert.That(File.Exists(logPath)).IsTrue();
            }
        }

        finally { RemoveScratchDirectory(directory); }
    }
}
