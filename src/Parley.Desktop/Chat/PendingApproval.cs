using Parley.Core;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class PendingApproval(ApprovalRequest request)
{
    private readonly TaskCompletionSource<ApprovalDecision> _decision =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Guid TurnId => request.TurnId;
    internal SavedSession? SelectionAtAdmission { get; set; }
    internal ToolCall Call => request.Call;
    internal ApprovalDecision? Decision => _decision.Task.IsCompletedSuccessfully ? _decision.Task.Result : null;
    internal Func<ApprovalDecision, bool>? CanRespond { get; set; }
    internal object? ResponseSync { get; init; }

    internal Task<ApprovalDecision> WaitAsync(CancellationToken token) => _decision.Task.WaitAsync(token);

    internal void AllowOnce() => Respond(new ApprovalDecision(true));

    internal void Respond(ApprovalDecision decision, PermissionMode? mode = null)
    {
        var resolved = decision with { ApprovedMode = mode };
        lock (ResponseSync ?? _decision)
        {
            if (CanRespond?.Invoke(resolved) != false)
                _decision.TrySetResult(resolved);
        }
    }
}
