using COMPEL.Tests.Services.Supervision;

namespace COMPEL.Tests.Endpoints;

/// <summary>
///     Verifies when the control plane refuses a synchronisation.
/// </summary>
public sealed class ControlPlaneEndpointsTests
{
    [Test]
    public async Task Running_Match_Servers_Refuse_A_Synchronisation()
    {
        using (Assert.Multiple())
        {
            // The Match Server Manager Is Stopped And Meant To Stay Stopped, So Only The Match Servers Still Running Refuse It
            await Assert.That(ControlPlaneEndpoints.RefusesSynchronisation(false, false, new FixedInstallationProcesses(4242))).IsTrue();
            await Assert.That(ControlPlaneEndpoints.RefusesSynchronisation(false, false, new FixedInstallationProcesses())).IsFalse();
        }
    }
}
