namespace COMPEL.Tests.Constants;

/// <summary>
///     Verifies that the exit codes by which the uptime sentry service tells COMPEL's ends apart cannot be taken for each other or for a clean exit.
/// </summary>
public sealed class ExitCodesTests
{
    [Test]
    public async Task The_Deliberate_End_Is_Not_Zero()
    {
        int[] exitCodes = [ 0, ExitCodes.DeliberateEnd ];

        await Assert.That(exitCodes).HasDistinctItems();
    }

    [Test]
    public async Task The_Unexpected_End_Is_Neither_Zero_Nor_The_Deliberate_End()
    {
        int[] exitCodes = [ 0, ExitCodes.DeliberateEnd, ExitCodes.UnexpectedEnd ];

        await Assert.That(exitCodes).HasDistinctItems();
    }

    [Test]
    public async Task An_Installation_Held_Elsewhere_Is_Neither_Zero_Nor_Any_Other_End()
    {
        int[] exitCodes = [ 0, ExitCodes.UnexpectedEnd, ExitCodes.DeliberateEnd, ExitCodes.InstallationHeldElsewhere ];

        await Assert.That(exitCodes).HasDistinctItems();
    }
}
