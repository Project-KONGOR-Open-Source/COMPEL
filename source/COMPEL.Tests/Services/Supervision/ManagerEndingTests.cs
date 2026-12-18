namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Verifies the order in which the manager and the rest of the installation are ended.
/// </summary>
public sealed class ManagerEndingTests
{
    [Test]
    public async Task A_Manager_That_Has_Answered_Is_Waited_For_However_Late_It_Exits_And_Nothing_Is_Swept_Before()
    {
        List<string> steps = [];
        TaskCompletionSource<int> exit = new ();

        Task ending = ManagerEnding.EndEverything(() => Record(steps, "quit", true), () => RecordWait(steps, "wait", exit.Task), () => steps.Add("kill"), () => steps.Add("sweep"), NullLogger.Instance);

        using (Assert.Multiple())
        {
            await Assert.That(ending.IsCompleted).IsFalse();
            await Assert.That(string.Join(",", steps)).IsEqualTo(string.Join(",", ["quit", "wait"]));
        }

        exit.SetResult(0);

        await ending;
    }

    [Test]
    public async Task The_Sweep_Follows_The_Exit_Of_A_Manager_That_Has_Answered()
    {
        List<string> steps = [];
        TaskCompletionSource<int> exit = new ();

        Task ending = ManagerEnding.EndEverything(() => Record(steps, "quit", true), () => RecordWait(steps, "wait", exit.Task), () => steps.Add("kill"), () => steps.Add("sweep"), NullLogger.Instance);

        steps.Add("exit");

        exit.SetResult(0);

        await ending;

        await Assert.That(string.Join(",", steps)).IsEqualTo(string.Join(",", ["quit", "wait", "exit", "sweep"]));
    }

    [Test]
    public async Task A_Manager_That_Fails_While_Ending_Is_Followed_By_The_Sweep_And_The_Log_Says_So()
    {
        List<string> steps = [];
        RecordingLogger logger = new ();

        await ManagerEnding.EndEverything(() => Record(steps, "quit", true), () => RecordWait(steps, "wait", Task.FromResult(3)), () => steps.Add("kill"), () => steps.Add("sweep"), logger);

        using (Assert.Multiple())
        {
            await Assert.That(string.Join(",", steps)).IsEqualTo(string.Join(",", ["quit", "wait", "sweep"]));
            await Assert.That(logger.Lines).Contains("The Match Server Manager Failed While Ending With Exit Code 3; The Sweep Ends What It Left");
        }
    }

    [Test]
    public async Task A_Manager_That_Does_Not_Answer_Has_Its_Tree_Killed_Before_The_Sweep()
    {
        List<string> steps = [];

        await ManagerEnding.EndEverything(() => Record(steps, "quit", false), () => RecordWait(steps, "wait", Task.FromResult(0)), () => steps.Add("kill"), () => steps.Add("sweep"), NullLogger.Instance);

        await Assert.That(string.Join(",", steps)).IsEqualTo(string.Join(",", ["quit", "kill", "sweep"]));
    }

    [Test]
    public async Task The_Sweep_Runs_Even_When_The_Kill_Throws()
    {
        List<string> steps = [];

        await Assert.That(async () => await ManagerEnding.EndEverything(() => Record(steps, "quit", false), () => Task.FromResult(0), () => throw new InvalidOperationException("The Kill Failed"), () => steps.Add("sweep"), NullLogger.Instance)).Throws<InvalidOperationException>();

        await Assert.That(string.Join(",", steps)).IsEqualTo(string.Join(",", ["quit", "sweep"]));
    }

    [Test]
    public async Task A_Quit_That_Throws_Goes_To_The_Kill_And_The_Sweep()
    {
        List<string> steps = [];

        await ManagerEnding.EndEverything(() => throw new InvalidOperationException("The Quit Failed"), () => RecordWait(steps, "wait", Task.FromResult(0)), () => steps.Add("kill"), () => steps.Add("sweep"), NullLogger.Instance);

        await Assert.That(string.Join(",", steps)).IsEqualTo("kill,sweep");
    }

    [Test]
    public async Task A_Wait_That_Throws_Goes_To_The_Kill_And_The_Sweep()
    {
        List<string> steps = [];

        await ManagerEnding.EndEverything(() => Record(steps, "quit", true), () => throw new InvalidOperationException("The Wait Failed"), () => steps.Add("kill"), () => steps.Add("sweep"), NullLogger.Instance);

        await Assert.That(string.Join(",", steps)).IsEqualTo("quit,kill,sweep");
    }

    private static Task<bool> Record(List<string> steps, string step, bool result)
    {
        steps.Add(step);

        return Task.FromResult(result);
    }

    private static Task<int> RecordWait(List<string> steps, string step, Task<int> exit)
    {
        steps.Add(step);

        return exit;
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
    }
}
