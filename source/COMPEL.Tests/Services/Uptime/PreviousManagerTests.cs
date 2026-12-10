namespace COMPEL.Tests.Services.Uptime;

/// <summary>
///     Verifies how the match server manager a COMPEL left running is handed on, and that it is ended alone, and only while it still runs with its start time.
/// </summary>
public sealed class PreviousManagerTests
{
    private static readonly PreviousManager Manager = new (4242, 639_012_345_678_901_234);

    [Test]
    public async Task A_Line_Reads_Back_Equal()
    {
        using (Assert.Multiple())
        {
            await Assert.That(Manager.ToString()).IsEqualTo("4242 639012345678901234");
            await Assert.That(PreviousManager.Parse(Manager.ToString())).IsEqualTo(Manager);
        }
    }

    [Test]
    public async Task Anything_Else_Is_No_Previous_Manager()
    {
        string?[] values =
        [
            null,
            string.Empty,
            "4242",
            "4242 ",
            " 4242 1000",
            "4242  1000",
            "4242 1000 1000",
            "4242 x",
            "x 1000",
            "-4242 1000",
            "0 1000",
            "4242 -1000",
            "4242.0 1000",
            "99999999999 1000"
        ];

        using (Assert.Multiple())
        {
            foreach (string? value in values)
                await Assert.That(PreviousManager.Parse(value)).IsNull();
        }
    }

    [Test]
    public async Task A_Running_Previous_Manager_With_Its_Start_Time_Is_Killed_Alone()
    {
        // Its Match Servers Still Run Beside It, Each With A Start Time Of Its Own
        Dictionary<int, long> startTimes = new () { [Manager.ProcessID] = Manager.StartTime, [4343] = Manager.StartTime + 1, [4444] = Manager.StartTime + 2 };
        List<int> killed = [];

        bool ended = Manager.EndIfStillRunning(processID => startTimes.TryGetValue(processID, out long startTime) ? startTime : null, killed.Add);

        using (Assert.Multiple())
        {
            await Assert.That(ended).IsTrue();
            await Assert.That(string.Join(",", killed)).IsEqualTo("4242");
        }
    }

    [Test]
    public async Task A_Previous_Manager_That_Has_Gone_Is_Left()
    {
        List<int> killed = [];

        bool ended = Manager.EndIfStillRunning(processID => null, killed.Add);

        using (Assert.Multiple())
        {
            await Assert.That(ended).IsFalse();
            await Assert.That(killed.Count).IsEqualTo(0);
        }
    }

    [Test]
    public async Task A_Process_With_Another_Start_Time_Is_Left()
    {
        List<int> killed = [];

        // Another Process Took The Process Number Once The Match Server Manager Had Gone
        bool ended = Manager.EndIfStillRunning(processID => Manager.StartTime + 1, killed.Add);

        using (Assert.Multiple())
        {
            await Assert.That(ended).IsFalse();
            await Assert.That(killed.Count).IsEqualTo(0);
        }
    }
}
