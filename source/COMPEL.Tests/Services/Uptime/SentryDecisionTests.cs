namespace COMPEL.Tests.Services.Uptime;

/// <summary>
///     Verifies when the uptime sentry service starts COMPEL again, how long it waits before it does, and when it ends the installation's processes as it ends itself.
/// </summary>
public sealed class SentryDecisionTests
{
    private static readonly TimeSpan SoonAfterItsStart = TimeSpan.FromSeconds(5);

    [Test]
    public async Task The_Dedicated_Exit_Code_Ends_The_Service()
    {
        await Assert.That(SentryDecision.Decide(ExitCodes.DeliberateEnd, toldToStop: false, SoonAfterItsStart, TimeSpan.Zero).Outcome).IsEqualTo(SentryOutcome.End);
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(134)]
    [Arguments(137)]
    public async Task Any_Other_Code_Restarts_COMPEL(int exitCode)
    {
        (SentryOutcome outcome, TimeSpan delay) = SentryDecision.Decide(exitCode, toldToStop: false, SoonAfterItsStart, TimeSpan.Zero);

        using (Assert.Multiple())
        {
            await Assert.That(outcome).IsEqualTo(SentryOutcome.Restart);
            await Assert.That(delay).IsEqualTo(TimeSpan.FromSeconds(2));
        }
    }

    [Test]
    public async Task Told_To_Stop_Never_Restarts_Whatever_The_Code()
    {
        // Windows Ends COMPEL With "STATUS_CONTROL_C_EXIT" When Its Window Closes
        int[] exitCodes = [ 0, 1, ExitCodes.DeliberateEnd, ExitCodes.InstallationHeldElsewhere, 134, 137, unchecked((int) 0xC000013A) ];

        using (Assert.Multiple())
        {
            foreach (int exitCode in exitCodes)
                await Assert.That(SentryDecision.Decide(exitCode, toldToStop: true, SoonAfterItsStart, TimeSpan.Zero).Outcome).IsEqualTo(SentryOutcome.End);
        }
    }

    [Test]
    public async Task A_Start_Refused_By_The_Lock_Ends_The_Service_Without_A_Sweep()
    {
        using (Assert.Multiple())
        {
            await Assert.That(SentryDecision.Decide(ExitCodes.InstallationHeldElsewhere, toldToStop: false, SoonAfterItsStart, TimeSpan.FromSeconds(2)).Outcome).IsEqualTo(SentryOutcome.End);
            await Assert.That(SentryDecision.Decide(ExitCodes.InstallationHeldElsewhere, toldToStop: true, SoonAfterItsStart, TimeSpan.FromSeconds(2)).Outcome).IsEqualTo(SentryOutcome.End);
            await Assert.That(SentryDecision.SweepsAfter(ExitCodes.InstallationHeldElsewhere)).IsFalse();
        }
    }

    [Test]
    public async Task Every_Other_End_Sweeps_The_Installation()
    {
        int[] exitCodes = [ 0, 1, ExitCodes.DeliberateEnd, 134, 137, unchecked((int) 0xC000013A) ];

        using (Assert.Multiple())
        {
            foreach (int exitCode in exitCodes)
                await Assert.That(SentryDecision.SweepsAfter(exitCode)).IsTrue();
        }
    }

    [Test]
    public async Task The_Delay_Doubles_While_COMPEL_Fails_Soon_After_Its_Start()
    {
        List<int> delays = [];

        TimeSpan delay = TimeSpan.Zero;

        for (int restart = 0; restart < 8; restart++)
        {
            delay = SentryDecision.Decide(134, toldToStop: false, SoonAfterItsStart, delay).Delay;

            delays.Add((int) delay.TotalSeconds);
        }

        await Assert.That(string.Join(", ", delays)).IsEqualTo("2, 4, 8, 16, 32, 60, 60, 60");
    }

    [Test]
    public async Task A_Failed_Start_Is_Tried_Again_Like_An_End_Soon_After_The_Start()
    {
        using (Assert.Multiple())
        {
            await Assert.That(SentryDecision.Decide(exitCode: null, toldToStop: false, TimeSpan.Zero, TimeSpan.Zero)).IsEqualTo((SentryOutcome.Restart, TimeSpan.FromSeconds(2)));
            await Assert.That(SentryDecision.Decide(exitCode: null, toldToStop: false, TimeSpan.Zero, TimeSpan.FromSeconds(2))).IsEqualTo((SentryOutcome.Restart, TimeSpan.FromSeconds(4)));
            await Assert.That(SentryDecision.Decide(exitCode: null, toldToStop: true, TimeSpan.Zero, TimeSpan.FromSeconds(2)).Outcome).IsEqualTo(SentryOutcome.End);
        }
    }

    [Test]
    public async Task A_Long_Run_Resets_The_Delay()
    {
        using (Assert.Multiple())
        {
            await Assert.That(SentryDecision.Decide(134, toldToStop: false, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(32)).Delay).IsEqualTo(TimeSpan.FromSeconds(2));
            await Assert.That(SentryDecision.Decide(134, toldToStop: false, TimeSpan.FromHours(1), TimeSpan.FromSeconds(60)).Delay).IsEqualTo(TimeSpan.FromSeconds(2));
            await Assert.That(SentryDecision.Decide(134, toldToStop: false, TimeSpan.FromSeconds(59), TimeSpan.FromSeconds(32)).Delay).IsEqualTo(TimeSpan.FromSeconds(60));
        }
    }
}
