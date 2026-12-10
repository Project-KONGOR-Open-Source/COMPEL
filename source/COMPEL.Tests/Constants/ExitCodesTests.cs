namespace COMPEL.Tests.Constants;

/// <summary>
///     Verifies that the exit codes by which the uptime sentry service tells COMPEL's ends apart cannot be taken for each other or for a clean exit.
/// </summary>
public sealed class ExitCodesTests
{
    [Test]
    public async Task The_Deliberate_End_Is_Not_Zero()
    {
        await Assert.That(ExitCodes.DeliberateEnd).IsNotEqualTo(0);
    }

    [Test]
    public async Task The_Unexpected_End_Is_Neither_Zero_Nor_The_Deliberate_End()
    {
        using (Assert.Multiple())
        {
            await Assert.That(ExitCodes.UnexpectedEnd).IsNotEqualTo(0);
            await Assert.That(ExitCodes.UnexpectedEnd).IsNotEqualTo(ExitCodes.DeliberateEnd);
        }
    }
}
