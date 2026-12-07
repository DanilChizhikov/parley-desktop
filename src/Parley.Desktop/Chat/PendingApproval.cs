using Parley.Core;

namespace Parley.Desktop.Chat;

internal sealed class PendingApproval(ApprovalRequest request)
{
    private readonly TaskCompletionSource<ApprovalDecision> _decision =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal ToolCall Call => request.Call;
    internal PermissionMode? ApprovedMode { get; private set; }

    internal Task<ApprovalDecision> WaitAsync(CancellationToken token) => _decision.Task.WaitAsync(token);

    internal void Respond(ApprovalDecision decision, PermissionMode? mode = null)
    {
        if (!_decision.Task.IsCompleted)
        {
            ApprovedMode = mode;
            _decision.TrySetResult(decision);
        }
    }
}
