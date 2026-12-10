namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Verifies when COMPEL ends the match server manager and its match servers once its host has stopped.
/// </summary>
public sealed class HostEndTests
{
    [Test]
    public async Task A_Stop_Ends_Everything()
    {
        await Assert.That(HostEnd.EndsEverything(waitThrew: false, anyHostedServiceFaulted: false)).IsTrue();
    }

    [Test]
    public async Task A_Faulted_Hosted_Service_Leaves_The_Servers_Running()
    {
        await Assert.That(HostEnd.EndsEverything(waitThrew: false, anyHostedServiceFaulted: true)).IsFalse();
    }

    [Test]
    public async Task A_Wait_That_Threw_Leaves_The_Servers_Running()
    {
        await Assert.That(HostEnd.EndsEverything(waitThrew: true, anyHostedServiceFaulted: false)).IsFalse();
    }
}
