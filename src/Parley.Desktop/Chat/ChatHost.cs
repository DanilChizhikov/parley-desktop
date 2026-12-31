using Parley.Core;

namespace Parley.Desktop.Chat;

internal sealed class ChatHost(
    Func<SessionEvent, ValueTask> publish,
    Func<PendingApproval, bool, ValueTask> updateApproval,
    Func<ToolCall, bool>? automaticallyApprove = null) : ISessionHost, IBackgroundActivityHost
{
    /// <summary>Receives work the backend does between turns. Called on a background thread.</summary>
    internal IBackgroundActivityHost? Activity { get; init; }
    internal bool DenyPlanExit { get; init; }
    internal Func<bool>? Retired { get; init; }
    internal object? ResponseSync { get; init; }

    private bool IsRetired => Retired?.Invoke() == true;
    internal Func<PendingApproval, CancellationToken, ValueTask<bool>>? ChatAutoApprove { get; init; }

    public ValueTask PublishAsync(SessionEvent message) => publish(message);

    public async ValueTask<ApprovalDecision> RequestApprovalAsync(ApprovalRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (IsRetired || DenyPlanExit && request.Call.IsPlanReview)
        {
            return new ApprovalDecision(false);
        }

        var pending = new PendingApproval(request) { CanRespond = decision => !decision.Allowed || !IsRetired, ResponseSync = ResponseSync };
        if (ChatAutoApprove is { } chatApproval && await chatApproval(pending, token))
        {
            token.ThrowIfCancellationRequested();
            pending.AllowOnce();
            if (pending.Decision is null)
                pending.Respond(new ApprovalDecision(false));
            return await pending.WaitAsync(token);
        }

        token.ThrowIfCancellationRequested();
        if (IsRetired)
            return new ApprovalDecision(false);
        if (automaticallyApprove?.Invoke(request.Call) == true)
        {
            pending.AllowOnce();
            if (pending.Decision is null)
                pending.Respond(new ApprovalDecision(false));
            return await pending.WaitAsync(token);
        }

        if (IsRetired)
            return new ApprovalDecision(false);
        await updateApproval(pending, true);
        try
        {
            return await pending.WaitAsync(token);
        }
        finally
        {
            await updateApproval(pending, false);
        }
    }

    public void OnBackgroundTurnPending()
    {
        if (!IsRetired)
            Activity?.OnBackgroundTurnPending();
    }

    public void OnBackgroundTasksChanged(IReadOnlyList<BackgroundTask> tasks)
    {
        if (!IsRetired)
            Activity?.OnBackgroundTasksChanged(tasks);
    }

    public void OnBackgroundTaskFinished(BackgroundTask task)
    {
        if (!IsRetired)
            Activity?.OnBackgroundTaskFinished(task);
    }
}
