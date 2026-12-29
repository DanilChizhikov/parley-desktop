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
    internal Func<ApprovalRequest, CancellationToken, ValueTask<bool>>? ChatAutoApprove { get; init; }

    public ValueTask PublishAsync(SessionEvent message) => publish(message);

    public async ValueTask<ApprovalDecision> RequestApprovalAsync(ApprovalRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (DenyPlanExit && request.Call.IsPlanReview)
        {
            return new ApprovalDecision(false);
        }

        if (ChatAutoApprove is { } chatApproval && await chatApproval(request, token))
        {
            token.ThrowIfCancellationRequested();
            return new ApprovalDecision(true);
        }

        token.ThrowIfCancellationRequested();
        if (automaticallyApprove?.Invoke(request.Call) == true)
        {
            return new ApprovalDecision(true);
        }

        var pending = new PendingApproval(request);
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

    public void OnBackgroundTurnPending() => Activity?.OnBackgroundTurnPending();

    public void OnBackgroundTasksChanged(IReadOnlyList<BackgroundTask> tasks) => Activity?.OnBackgroundTasksChanged(tasks);

    public void OnBackgroundTaskFinished(BackgroundTask task) => Activity?.OnBackgroundTaskFinished(task);
}
