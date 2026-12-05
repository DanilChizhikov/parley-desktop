using Parley.Core;

namespace Parley.Desktop.Chat;

internal sealed class ChatHost(
    Func<SessionEvent, ValueTask> publish,
    Func<PendingApproval, bool, ValueTask> updateApproval) : ISessionHost
{
    public ValueTask PublishAsync(SessionEvent message) => publish(message);

    public async ValueTask<ApprovalDecision> RequestApprovalAsync(ApprovalRequest request, CancellationToken token)
    {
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
}
