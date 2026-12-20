using Parley.Core;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class PlanFollowUp
{
    private readonly List<string> _answers = [];
    private ApprovalDecision? _decision;
    private bool _continued;

    internal void Record(ToolCall call, ApprovalDecision decision)
    {
        if (call.IsDeferredQuestion && decision.Allowed && decision.UpdatedArgumentsJson is { } answers)
        {
            _answers.Add(call.ArgumentsJson + "\n" + answers);
        }
        if (call.IsPlanReview)
        {
            _decision = decision;
            _continued = false;
        }
    }

    internal void StartedWork()
    {
        if (_decision is not null)
        {
            _continued = true;
        }
    }

    internal (string Prompt, PermissionMode Mode)? Next(BackendKind kind, PermissionMode current)
    {
        if (_answers.Count > 0 && kind == BackendKind.Codex)
        {
            var instruction = current == PermissionMode.Plan
                ? "Revise the plan using these answers and present it for approval."
                : "Continue using these answers.";
            return (instruction + "\n" + string.Join("\n", _answers), current);
        }

        if (kind is not (BackendKind.Codex or BackendKind.Claude) || _decision == null)
        {
            return null;
        }
        if (_decision is { Allowed: true, ApprovedMode: { } mode } && (kind == BackendKind.Codex || !_continued))
        {
            return ("Implement the plan.", mode);
        }
        if (kind == BackendKind.Codex && !_decision.Allowed && !string.IsNullOrWhiteSpace(_decision.Message))
        {
            return (_decision.Message, PermissionMode.Plan);
        }

        return null;
    }
}
