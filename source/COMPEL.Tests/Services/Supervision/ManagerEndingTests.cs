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

        await ManagerEnding.EndEverything(() => Record(steps, "quit", true), limit => RecordWait(steps, "wait", true), () => steps.Add("kill"), () => steps.Add("sweep"), NullLogger.Instance);

        await Assert.That(string.Join(",", steps)).IsEqualTo(string.Join(",", ["quit", "wait", "sweep"]));
    }

    [Test]
    public async Task A_Failed_Quit_Goes_Straight_To_The_Kill()
    {
        List<string> steps = [];

        await ManagerEnding.EndEverything(() => Record(steps, "quit", false), limit => RecordWait(steps, "wait", true), () => steps.Add("kill"), () => steps.Add("sweep"), NullLogger.Instance);

        await Assert.That(string.Join(",", steps)).IsEqualTo(string.Join(",", ["quit", "kill", "sweep"]));
    }

    [Test]
    public async Task A_Manager_Still_Running_After_The_Wait_Is_Killed()
    {
        List<string> steps = [];
        TimeSpan waited = TimeSpan.Zero;

        await ManagerEnding.EndEverything(() => Record(steps, "quit", true), limit => { waited = limit; return RecordWait(steps, "wait", false); }, () => steps.Add("kill"), () => steps.Add("sweep"), NullLogger.Instance);

        using (Assert.Multiple())
        {
            await Assert.That(string.Join(",", steps)).IsEqualTo(string.Join(",", ["quit", "wait", "kill", "sweep"]));
            await Assert.That(waited).IsEqualTo(TimeSpan.FromSeconds(10));
        }
    }

    [Test]
    public async Task The_Sweep_Runs_Even_When_The_Kill_Throws()
    {
        List<string> steps = [];

        await Assert.That(async () => await ManagerEnding.EndEverything(() => Record(steps, "quit", false), limit => true, () => throw new InvalidOperationException("The Kill Failed"), () => steps.Add("sweep"), NullLogger.Instance)).Throws<InvalidOperationException>();

        await Assert.That(string.Join(",", steps)).IsEqualTo(string.Join(",", ["quit", "sweep"]));
    }

    [Test]
    public async Task A_Quit_That_Throws_Goes_To_The_Kill_And_The_Sweep()
    {
        List<string> steps = [];

        await ManagerEnding.EndEverything(() => throw new InvalidOperationException("The Quit Failed"), limit => RecordWait(steps, "wait", true), () => steps.Add("kill"), () => steps.Add("sweep"), NullLogger.Instance);

        await Assert.That(string.Join(",", steps)).IsEqualTo("kill,sweep");
    }

    [Test]
    public async Task A_Wait_That_Throws_Goes_To_The_Kill_And_The_Sweep()
    {
        List<string> steps = [];

        await ManagerEnding.EndEverything(() => Record(steps, "quit", true), limit => throw new InvalidOperationException("The Wait Failed"), () => steps.Add("kill"), () => steps.Add("sweep"), NullLogger.Instance);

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
