namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Verifies that the crashed match server manager's console log and error stream file are kept under the time of the exit, and that the kept copies of each stay bounded.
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

    private static string KeptName(string keptPrefix, DateTime time) => $"{keptPrefix}{time:yyyy-MM-dd-HH-mm-ss-fff}.log";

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
    public async Task The_Crashed_Error_Stream_File_Is_Kept_Under_Its_Time_And_Stays_In_Place_For_The_Survivors_That_Write_To_It()
    {
        string directory = ScratchDirectory();

        try
        {
            File.WriteAllText(Path.Combine(directory, "error-stream.log"), "crashed lines");

            CrashedManagerLog.Keep(directory, ExitedAt, NullLogger.Instance);

            using (Assert.Multiple())
            {
                await Assert.That(File.ReadAllText(Path.Combine(directory, "error-stream.log"))).IsEqualTo("crashed lines");
                await Assert.That(File.ReadAllText(Path.Combine(directory, "error-stream-crashed-2026-12-10-08-30-15-123.log"))).IsEqualTo("crashed lines");
            }
        }

        finally { RemoveScratchDirectory(directory); }
    }

    [Test]
    public async Task Keeping_The_Error_Stream_File_Again_Replaces_Its_Copy_With_What_The_Survivors_Wrote_Since()
    {
        string directory = ScratchDirectory();

        try
        {
            string path = Path.Combine(directory, "error-stream.log");
            File.WriteAllText(path, "crashed lines");

            CrashedManagerLog.Keep(directory, ExitedAt, NullLogger.Instance);

            File.AppendAllText(path, " survivor lines");

            CrashedManagerLog.KeepErrorStreamAgain(directory, ExitedAt, NullLogger.Instance);

            using (Assert.Multiple())
            {
                await Assert.That(File.ReadAllText(path)).IsEqualTo("crashed lines survivor lines");
                await Assert.That(Directory.GetFiles(directory, "error-stream-crashed-*.log").Length).IsEqualTo(1);
                await Assert.That(File.ReadAllText(Path.Combine(directory, "error-stream-crashed-2026-12-10-08-30-15-123.log"))).IsEqualTo("crashed lines survivor lines");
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
    [Arguments("console.log", "console-crashed-")]
    [Arguments("error-stream.log", "error-stream-crashed-")]
    public async Task Only_The_Newest_10_Kept_Copies_Remain(string fileName, string keptPrefix)
    {
        string directory = ScratchDirectory();

        try
        {
            for (int index = 1; index <= 12; index++)
                File.WriteAllText(Path.Combine(directory, KeptName(keptPrefix, ExitedAt.AddHours(-index))), "old");

            File.WriteAllText(Path.Combine(directory, fileName), "new");

            CrashedManagerLog.Keep(directory, ExitedAt, NullLogger.Instance);

            string[] remaining = Directory.GetFiles(directory, $"{keptPrefix}*.log").Select(Path.GetFileName).Order().ToArray()!;

            using (Assert.Multiple())
            {
                await Assert.That(remaining.Length).IsEqualTo(10);
                await Assert.That(remaining).Contains(KeptName(keptPrefix, ExitedAt));
                await Assert.That(remaining).Contains(KeptName(keptPrefix, ExitedAt.AddHours(-9)));
                await Assert.That(remaining).DoesNotContain(KeptName(keptPrefix, ExitedAt.AddHours(-10)));
                await Assert.That(remaining).DoesNotContain(KeptName(keptPrefix, ExitedAt.AddHours(-12)));
            }
        }

        finally { RemoveScratchDirectory(directory); }
    }

    [Test]
    [Arguments("console.log", "console-crashed-")]
    [Arguments("error-stream.log", "error-stream-crashed-")]
    public async Task Other_Files_Are_Never_Removed(string fileName, string keptPrefix)
    {
        string directory = ScratchDirectory();

        try
        {
            string[] others = [$"{keptPrefix.TrimEnd('-')}.log", $"{keptPrefix}old.txt", $"{Path.GetFileNameWithoutExtension(fileName)}-2026.log", "notes.log", $"{fileName}.bak"];

            foreach (string other in others)
                File.WriteAllText(Path.Combine(directory, other), "other");

            for (int index = 1; index <= 12; index++)
                File.WriteAllText(Path.Combine(directory, KeptName(keptPrefix, ExitedAt.AddHours(-index))), "old");

            File.WriteAllText(Path.Combine(directory, fileName), "new");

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
    [Arguments("console.log", "console-crashed-")]
    [Arguments("error-stream.log", "error-stream-crashed-")]
    public async Task A_Keep_That_Fails_Does_Not_Throw(string fileName, string keptPrefix)
    {
        string directory = ScratchDirectory();

        try
        {
            string path = Path.Combine(directory, fileName);
            File.WriteAllText(path, "held");

            // An Existing Directory Of The Target's Name Makes The Keep Fail On Every Platform, While A Held File Would Not Make It Fail Everywhere
            Directory.CreateDirectory(Path.Combine(directory, KeptName(keptPrefix, ExitedAt)));

            using FileStream held = new (path, FileMode.Open, FileAccess.Read, FileShare.None);

            Exception? thrown = null;

            try { CrashedManagerLog.Keep(directory, ExitedAt, NullLogger.Instance); }
            catch (Exception exception) { thrown = exception; }

            using (Assert.Multiple())
            {
                await Assert.That(thrown).IsNull();
                await Assert.That(File.Exists(path)).IsTrue();
            }
        }

        finally { RemoveScratchDirectory(directory); }
    }
}
