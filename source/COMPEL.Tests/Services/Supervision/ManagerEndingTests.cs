namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Verifies the order in which the manager and the rest of the installation are ended.
/// </summary>
public sealed class ManagerEndingTests
{
    [Test]
    public async Task A_Quit_That_Ends_The_Manager_Skips_The_Kill_But_Not_The_Sweep()
    {
        List<string> steps = [];

        await ManagerEnding.EndEverything(() => Record(steps, "quit", true), limit => RecordWait(steps, "wait", true), () => steps.Add("kill"), () => RecordWait(steps, "check", false), () => steps.Add("sweep"), TimeProvider.System, NullLogger.Instance);

        await Assert.That(string.Join(",", steps)).IsEqualTo(string.Join(",", ["quit", "wait", "check", "sweep"]));
    }

    [Test]
    public async Task A_Failed_Quit_Goes_Straight_To_The_Kill()
    {
        List<string> steps = [];

        await ManagerEnding.EndEverything(() => Record(steps, "quit", false), limit => RecordWait(steps, "wait", true), () => steps.Add("kill"), () => RecordWait(steps, "check", true), () => steps.Add("sweep"), TimeProvider.System, NullLogger.Instance);

        await Assert.That(string.Join(",", steps)).IsEqualTo(string.Join(",", ["quit", "kill", "sweep"]));
    }

    [Test]
    public async Task A_Manager_Still_Running_After_The_Wait_Is_Killed()
    {
        List<string> steps = [];
        TimeSpan waited = TimeSpan.Zero;

        await ManagerEnding.EndEverything(() => Record(steps, "quit", true), limit => { waited = limit; return RecordWait(steps, "wait", false); }, () => steps.Add("kill"), () => RecordWait(steps, "check", true), () => steps.Add("sweep"), TimeProvider.System, NullLogger.Instance);

        using (Assert.Multiple())
        {
            await Assert.That(string.Join(",", steps)).IsEqualTo(string.Join(",", ["quit", "wait", "kill", "sweep"]));
            await Assert.That(waited).IsEqualTo(TimeSpan.FromSeconds(10));
        }
    }

    [Test]
    public async Task The_Match_Servers_Of_A_Manager_That_Exited_Are_Waited_For_Until_They_Are_Gone()
    {
        List<string> steps = [];
        InstantTimeProvider clock = new ();
        int checks = 0;

        await ManagerEnding.EndEverything(() => Record(steps, "quit", true), limit => RecordWait(steps, "wait", true), () => steps.Add("kill"), () => RecordWait(steps, "check", ++checks < 3), () => steps.Add("sweep"), clock, NullLogger.Instance);

        using (Assert.Multiple())
        {
            await Assert.That(string.Join(",", steps)).IsEqualTo(string.Join(",", ["quit", "wait", "check", "check", "check", "sweep"]));
            await Assert.That(clock.Elapsed).IsEqualTo(TimeSpan.FromMilliseconds(100));
        }
    }

    [Test]
    public async Task Match_Servers_Still_Running_At_The_Limit_Are_Swept()
    {
        List<string> steps = [];
        InstantTimeProvider clock = new ();
        int checks = 0;

        await ManagerEnding.EndEverything(() => Record(steps, "quit", true), limit => RecordWait(steps, "wait", true), () => steps.Add("kill"), () => { checks++; return true; }, () => steps.Add("sweep"), clock, NullLogger.Instance);

        using (Assert.Multiple())
        {
            await Assert.That(string.Join(",", steps)).IsEqualTo(string.Join(",", ["quit", "wait", "sweep"]));
            await Assert.That(clock.Elapsed).IsEqualTo(TimeSpan.FromSeconds(2));
            await Assert.That(checks).IsEqualTo(41);
        }
    }

    [Test]
    public async Task A_Manager_That_Did_Not_End_Cleanly_Leaves_No_Wait_For_Its_Match_Servers()
    {
        List<string> unanswered = [];
        List<string> unexited = [];
        InstantTimeProvider clock = new ();

        await ManagerEnding.EndEverything(() => Record(unanswered, "quit", false), limit => RecordWait(unanswered, "wait", true), () => unanswered.Add("kill"), () => RecordWait(unanswered, "check", true), () => unanswered.Add("sweep"), clock, NullLogger.Instance);
        await ManagerEnding.EndEverything(() => Record(unexited, "quit", true), limit => RecordWait(unexited, "wait", false), () => unexited.Add("kill"), () => RecordWait(unexited, "check", true), () => unexited.Add("sweep"), clock, NullLogger.Instance);

        using (Assert.Multiple())
        {
            await Assert.That(string.Join(",", unanswered)).IsEqualTo(string.Join(",", ["quit", "kill", "sweep"]));
            await Assert.That(string.Join(",", unexited)).IsEqualTo(string.Join(",", ["quit", "wait", "kill", "sweep"]));
            await Assert.That(clock.Elapsed).IsEqualTo(TimeSpan.Zero);
        }
    }

    [Test]
    public async Task The_Sweep_Runs_Even_When_The_Kill_Throws()
    {
        List<string> steps = [];

        await Assert.That(async () => await ManagerEnding.EndEverything(() => Record(steps, "quit", false), limit => true, () => throw new InvalidOperationException("The Kill Failed"), () => false, () => steps.Add("sweep"), TimeProvider.System, NullLogger.Instance)).Throws<InvalidOperationException>();

        await Assert.That(string.Join(",", steps)).IsEqualTo(string.Join(",", ["quit", "sweep"]));
    }

    [Test]
    public async Task The_Sweep_Runs_Even_When_Looking_For_The_Match_Servers_Throws()
    {
        List<string> steps = [];

        await Assert.That(async () => await ManagerEnding.EndEverything(() => Record(steps, "quit", true), limit => RecordWait(steps, "wait", true), () => steps.Add("kill"), () => throw new InvalidOperationException("The Check Failed"), () => steps.Add("sweep"), TimeProvider.System, NullLogger.Instance)).Throws<InvalidOperationException>();

        await Assert.That(string.Join(",", steps)).IsEqualTo(string.Join(",", ["quit", "wait", "sweep"]));
    }

    [Test]
    public async Task A_Quit_That_Throws_Goes_To_The_Kill_And_The_Sweep()
    {
        List<string> steps = [];

        await ManagerEnding.EndEverything(() => throw new InvalidOperationException("The Quit Failed"), limit => RecordWait(steps, "wait", true), () => steps.Add("kill"), () => RecordWait(steps, "check", true), () => steps.Add("sweep"), TimeProvider.System, NullLogger.Instance);

        await Assert.That(string.Join(",", steps)).IsEqualTo("kill,sweep");
    }

    [Test]
    public async Task A_Wait_That_Throws_Goes_To_The_Kill_And_The_Sweep()
    {
        List<string> steps = [];

        await ManagerEnding.EndEverything(() => Record(steps, "quit", true), limit => throw new InvalidOperationException("The Wait Failed"), () => steps.Add("kill"), () => RecordWait(steps, "check", true), () => steps.Add("sweep"), TimeProvider.System, NullLogger.Instance);

        await Assert.That(string.Join(",", steps)).IsEqualTo("quit,kill,sweep");
    }

    private static Task<bool> Record(List<string> steps, string step, bool result)
    {
        steps.Add(step);

        return Task.FromResult(result);
    }

    private static bool RecordWait(List<string> steps, string step, bool result)
    {
        steps.Add(step);

        return result;
    }
}
