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
    internal Func<PendingApproval, CancellationToken, ValueTask<bool>>? ChatAutoApprove { get; init; }

    public ValueTask PublishAsync(SessionEvent message) => publish(message);

    public async ValueTask<ApprovalDecision> RequestApprovalAsync(ApprovalRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (DenyPlanExit && request.Call.IsPlanReview)
        {
            return new ApprovalDecision(false);
        }

        var pending = new PendingApproval(request);
        if (ChatAutoApprove is { } chatApproval && await chatApproval(pending, token))
        {
            token.ThrowIfCancellationRequested();
            pending.AllowOnce();
            return await pending.WaitAsync(token);
        }

        token.ThrowIfCancellationRequested();
        if (automaticallyApprove?.Invoke(request.Call) == true)
        {
            pending.AllowOnce();
            return await pending.WaitAsync(token);
        }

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
