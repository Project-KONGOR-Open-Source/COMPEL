using System.Diagnostics;

namespace COMPEL.Tests.Services.Uptime;

/// <summary>
///     Verifies that a process's start time reads the same at every read, and that a process that has gone has none.
/// </summary>
public sealed class ProcessStartTimeTests
{
    [Test]
    public async Task A_Running_Process_Has_A_Start_Time()
    {
        using Process process = StartStandIn();

        try
        {
            await Assert.That(ProcessStartTime.Of(process.Id)).IsNotNull();
        }

        finally
        {
            await End(process);
        }
    }

    [Test]
    public async Task Two_Reads_Of_One_Process_Agree()
    {
        using Process process = StartStandIn();

        try
        {
            long? first = ProcessStartTime.Of(process.Id);
            long? second = ProcessStartTime.Of(process.Id);

            using (Assert.Multiple())
            {
                await Assert.That(first).IsNotNull();
                await Assert.That(second).IsEqualTo(first);
            }
        }

        finally
        {
            await End(process);
        }
    }

    [Test]
    public async Task A_Process_That_Has_Gone_Has_None()
    {
        int processID;

        using (Process process = StartStandIn())
        {
            processID = process.Id;

            await End(process);
        }

        await Assert.That(ProcessStartTime.Of(processID)).IsNull();
    }

    [Test]
    public async Task A_Name_With_Spaces_And_Brackets_Does_Not_Shift_The_Start_Time()
    {
        // Every Field Other Than The Start Time Holds Its Own Number, So A Shift By One Field Reads Another Value
        const string line = "1234 ((a) b)) S 4 5 6 7 8 9 10 11 12 13 14 15 16 17 18 19 20 21 4242 23 24 25\n";

        await Assert.That(ProcessStartTime.FromStatLine(line)).IsEqualTo(4242);
    }

    [Test]
    public async Task A_Malformed_Stat_Line_Has_None()
    {
        string[] lines =
        [
            string.Empty,

            // No Closing Bracket
            "1234 a S 4 5 6 7 8 9 10 11 12 13 14 15 16 17 18 19 20 21 4242 23 24 25\n",

            // No Start Time
            "1234 (a) S 4 5 6 7 8 9 10 11 12 13 14 15 16 17 18 19 20 21\n",

            // A Start Time That Is Not A Number
            "1234 (a) S 4 5 6 7 8 9 10 11 12 13 14 15 16 17 18 19 20 21 x 23 24 25\n"
        ];

        using (Assert.Multiple())
        {
            foreach (string line in lines)
                await Assert.That(ProcessStartTime.FromStatLine(line)).IsNull();
        }
    }

    private static Process StartStandIn()
    {
        ProcessStartInfo startInfo = OperatingSystem.IsWindows()
            ? new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }
            : new ProcessStartInfo("sleep", "60") { UseShellExecute = false };

        return Process.Start(startInfo) ?? throw new InvalidOperationException("The Stand-In Could Not Be Started");
    }

    private static async Task End(Process process)
    {
        if (process.HasExited is false)
            process.Kill(entireProcessTree: true);

        await process.WaitForExitAsync();
    }
}
