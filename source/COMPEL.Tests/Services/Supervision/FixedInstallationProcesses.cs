namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Stands in for the installation's processes with a fixed list, for the decisions that depend on whether any of them runs.
/// </summary>
internal sealed class FixedInstallationProcesses(params int[] processIDs) : IInstallationProcesses
{
    public IReadOnlyList<int> List() => processIDs;

    public void KillAll() => throw new InvalidOperationException("No Test Using This Double Ends A Process");
}
