namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Verifies that the console log and error stream file of a match server manager that has ended are kept under the time of the exit, and that the kept copies of each stay bounded.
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
    public async Task An_Exit_Code_Of_0_Keeps_The_Files_Under_The_Ended_Name()
    {
        string directory = ScratchDirectory();
        RecordingLogger logger = new ();

        try
        {
            File.WriteAllText(Path.Combine(directory, "console.log"), "manager lines");
            File.WriteAllText(Path.Combine(directory, "error-stream.log"), "manager lines");

            CrashedManagerLog.Keep(directory, ExitedAt, logger, exitCode: 0);

            using (Assert.Multiple())
            {
                await Assert.That(File.Exists(Path.Combine(directory, "console.log"))).IsFalse();
                await Assert.That(File.ReadAllText(Path.Combine(directory, "console-ended-2026-12-10-08-30-15-123.log"))).IsEqualTo("manager lines");
                await Assert.That(File.ReadAllText(Path.Combine(directory, "error-stream.log"))).IsEqualTo("manager lines");
                await Assert.That(File.ReadAllText(Path.Combine(directory, "error-stream-ended-2026-12-10-08-30-15-123.log"))).IsEqualTo("manager lines");
                await Assert.That(Directory.GetFiles(directory, "*-crashed-*.log")).IsEmpty();
                await Assert.That(logger.Lines).Contains("Kept The Match Server Manager's console.log As console-ended-2026-12-10-08-30-15-123.log");
                await Assert.That(logger.Lines).Contains("Kept The Match Server Manager's error-stream.log As error-stream-ended-2026-12-10-08-30-15-123.log");
                await Assert.That(logger.Lines.Any(line => line.Contains("Crashed"))).IsFalse();
            }
        }

        finally { RemoveScratchDirectory(directory); }
    }

    [Test]
    [Arguments(-1)]
    [Arguments(98)]
    [Arguments(137)]
    [Arguments(null)]
    public async Task Any_Other_Exit_Code_Keeps_The_Files_Under_The_Crashed_Name(int? exitCode)
    {
        string directory = ScratchDirectory();
        RecordingLogger logger = new ();

        try
        {
            File.WriteAllText(Path.Combine(directory, "console.log"), "manager lines");
            File.WriteAllText(Path.Combine(directory, "error-stream.log"), "manager lines");

            CrashedManagerLog.Keep(directory, ExitedAt, logger, exitCode);

            using (Assert.Multiple())
            {
                await Assert.That(File.ReadAllText(Path.Combine(directory, "console-crashed-2026-12-10-08-30-15-123.log"))).IsEqualTo("manager lines");
                await Assert.That(File.ReadAllText(Path.Combine(directory, "error-stream-crashed-2026-12-10-08-30-15-123.log"))).IsEqualTo("manager lines");
                await Assert.That(Directory.GetFiles(directory, "*-ended-*.log")).IsEmpty();
                await Assert.That(logger.Lines).Contains("Kept The Crashed Match Server Manager's console.log As console-crashed-2026-12-10-08-30-15-123.log");
                await Assert.That(logger.Lines).Contains("Kept The Crashed Match Server Manager's error-stream.log As error-stream-crashed-2026-12-10-08-30-15-123.log");
            }
        }

        finally { RemoveScratchDirectory(directory); }
    }

    [Test]
    public async Task Keeping_Under_The_Ended_Name_Leaves_The_Crashed_Copies_Alone()
    {
        string directory = ScratchDirectory();

        try
        {
            for (int index = 1; index <= 12; index++)
                File.WriteAllText(Path.Combine(directory, KeptName("console-crashed-", ExitedAt.AddHours(-index))), "old");

            File.WriteAllText(Path.Combine(directory, "console.log"), "new");

            CrashedManagerLog.Keep(directory, ExitedAt, NullLogger.Instance, exitCode: 0);

            using (Assert.Multiple())
            {
                await Assert.That(Directory.GetFiles(directory, "console-crashed-*.log").Length).IsEqualTo(12);
                await Assert.That(Directory.GetFiles(directory, "console-ended-*.log").Length).IsEqualTo(1);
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
    [Arguments("console.log", "console-crashed-", null)]
    [Arguments("error-stream.log", "error-stream-crashed-", null)]
    [Arguments("console.log", "console-ended-", 0)]
    [Arguments("error-stream.log", "error-stream-ended-", 0)]
    public async Task Only_The_Newest_10_Kept_Copies_Remain(string fileName, string keptPrefix, int? exitCode)
    {
        string directory = ScratchDirectory();

        try
        {
            for (int index = 1; index <= 12; index++)
                File.WriteAllText(Path.Combine(directory, KeptName(keptPrefix, ExitedAt.AddHours(-index))), "old");

            File.WriteAllText(Path.Combine(directory, fileName), "new");

            CrashedManagerLog.Keep(directory, ExitedAt, NullLogger.Instance, exitCode);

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
    [Arguments("console.log", "console-crashed-", null)]
    [Arguments("error-stream.log", "error-stream-crashed-", null)]
    [Arguments("console.log", "console-ended-", 0)]
    [Arguments("error-stream.log", "error-stream-ended-", 0)]
    public async Task Other_Files_Are_Never_Removed(string fileName, string keptPrefix, int? exitCode)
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

            CrashedManagerLog.Keep(directory, ExitedAt, NullLogger.Instance, exitCode);

            using (Assert.Multiple())
            {
                foreach (string other in others)
                    await Assert.That(File.Exists(Path.Combine(directory, other))).IsTrue();
            }
        }

        finally { RemoveScratchDirectory(directory); }
    }

    [Test]
    [Arguments("console.log", "console-crashed-", null)]
    [Arguments("error-stream.log", "error-stream-crashed-", null)]
    [Arguments("console.log", "console-ended-", 0)]
    [Arguments("error-stream.log", "error-stream-ended-", 0)]
    public async Task A_Keep_That_Fails_Does_Not_Throw(string fileName, string keptPrefix, int? exitCode)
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

            try { CrashedManagerLog.Keep(directory, ExitedAt, NullLogger.Instance, exitCode); }
            catch (Exception exception) { thrown = exception; }

            using (Assert.Multiple())
            {
                await Assert.That(thrown).IsNull();
                await Assert.That(File.Exists(path)).IsTrue();
            }
        }

        finally { RemoveScratchDirectory(directory); }
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
    }
}
