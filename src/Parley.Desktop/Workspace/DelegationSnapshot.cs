namespace Parley.Desktop.Workspace;

internal sealed record DelegationSnapshot(Guid ParentId, IReadOnlyList<DelegationRow> Rows)
{
    internal DelegationSnapshot AsInterrupted()
    {
        var rows = Rows.Select(row => row.IsPending ? row with { Status = DelegationStatus.Interrupted } : row).ToArray();
        return this with { Rows = rows };
    }
}
