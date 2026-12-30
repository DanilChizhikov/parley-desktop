using Avalonia.Controls;
using Parley.Core;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Chat.UnityDiagnostics;

namespace Parley.Desktop.Chat.Cards;

internal enum RequestCardKind
{
    Permission,
    ProtectedPermission,
    Question,
    PlanReview,
    Delegation,
    EnterPlan
}

internal static class RequestCards
{
    internal static RequestCardKind Classify(ToolCall call)
    {
        if (new ApprovalForm(call).Questions.Count > 0)
            return RequestCardKind.Question;
        if (call.IsPlanReview)
            return RequestCardKind.PlanReview;
        if (call.Name == DesktopSessionTools.DelegateTask)
            return RequestCardKind.Delegation;
        if (call.Name == "EnterPlanMode")
            return RequestCardKind.EnterPlan;

        // These requests may use a permission-shaped card, but they are
        // decisions about new authority or control, not ordinary tool access.
        if (call.IsDeferredQuestion || UnityDiagnosticTools.NeedsApproval(call.Name) ||
            call.Name is "AskUserQuestion" or DesktopSessionTools.AskUser or "ExitPlanMode" or
                "RequestPermissions" or "EnterWorktree" or "ExitWorktree" or DesktopSessionTools.SubmitLeadPlan ||
            ToolClassifier.Classify(call.Name) == ToolKind.Agent ||
            call.Name == "Bash" && ToolArguments.Parse(call.ArgumentsJson)?.Text("kind") == "humanCommand")
            return RequestCardKind.ProtectedPermission;

        return RequestCardKind.Permission;
    }

    internal static (Control Card, string Tone) Create(PendingApproval pending, RequestCardContext context) =>
        Classify(pending.Call) switch
        {
            RequestCardKind.Question => (new QuestionCard(pending, new ApprovalForm(pending.Call), context), "question"),
            RequestCardKind.PlanReview => (new PlanReviewCard(pending, context), "plan"),
            RequestCardKind.Delegation => (new DelegateCard(pending, context), "attention"),
            RequestCardKind.EnterPlan => (new EnterPlanCard(pending), "plan"),
            _ => (new PermissionCard(pending, context), "attention")
        };
}
