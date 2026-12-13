using Avalonia.Controls;

namespace Parley.Desktop.Chat.Cards;

internal static class RequestCards
{
    internal static (Control Card, string Tone) Create(PendingApproval pending, RequestCardContext context)
    {
        var call = pending.Call;
        var form = new ApprovalForm(call);
        if (form.Questions.Count > 0)
        {
            return (new QuestionCard(pending, form, context), "attention");
        }

        if (call.IsPlanReview)
        {
            return (new PlanReviewCard(pending, context), "plan");
        }

        if (call.Name == DesktopSessionTools.DelegateTask)
        {
            return (new DelegateCard(pending, context), "attention");
        }

        return call.Name == "EnterPlanMode"
            ? (new EnterPlanCard(pending), "plan")
            : (new PermissionCard(pending, context), "attention");
    }
}
