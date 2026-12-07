using Parley.Core;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class DelegationStep(ChatDelegation request)
{
    private readonly TaskCompletionSource _reviewed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal ChatDelegation Request { get; } = request;
    internal Guid Id { get; } = Guid.NewGuid();
    internal Guid? ChildId { get; private set; }
    internal DelegationStatus Status { get; private set; } = DelegationStatus.Queued;
    internal DelegationResult? Result { get; private set; }

    internal void Start(Guid child)
    {
        ChildId = child;
        Status = DelegationStatus.Running;
    }

    internal void Report(DelegationResult result, bool review)
    {
        Result = result;
        Status = review ? DelegationStatus.AwaitingReview : ResultStatus();
    }

    internal bool Decide(bool include)
    {
        if (Status != DelegationStatus.AwaitingReview)
        {
            return false;
        }

        Status = include ? ResultStatus() : DelegationStatus.Withheld;
        _reviewed.TrySetResult();
        return true;
    }

    internal Task WaitForReviewAsync(CancellationToken token) => _reviewed.Task.WaitAsync(token);

    internal void Finish(TurnStatus status)
    {
        if (Status is not (DelegationStatus.Queued or DelegationStatus.Running or DelegationStatus.AwaitingReview or DelegationStatus.Ready))
        {
            return;
        }

        Status = status switch
        {
            TurnStatus.Completed when Status == DelegationStatus.Ready => DelegationStatus.Delivered,
            TurnStatus.Cancelled => DelegationStatus.Cancelled,
            _ => DelegationStatus.Failed
        };
    }

    internal DelegationRow Snapshot()
    {
        var title = SavedSession.TitleFromPrompt(Request.Prompt);
        return new DelegationRow(Id, Request.Role, title) { ChildId = ChildId, Status = Status };
    }

    private DelegationStatus ResultStatus() => Result?.Status == TurnStatus.Completed
        ? DelegationStatus.Ready : DelegationStatus.Failed;
}
