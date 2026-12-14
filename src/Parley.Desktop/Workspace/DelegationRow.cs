namespace Parley.Desktop.Workspace;

internal sealed record DelegationRow(Guid Id, string Role, string Title)
{
    public Guid? ChildId { get; init; }
    public DelegationStatus Status { get; init; }

    internal bool IsPending => Status is DelegationStatus.Queued or DelegationStatus.Running or DelegationStatus.AwaitingReview or DelegationStatus.Ready;
}
