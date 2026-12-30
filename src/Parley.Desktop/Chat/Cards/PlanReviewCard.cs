using Avalonia.Controls;
using Parley.Core;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Cards;

internal sealed class PlanReviewCard : StackPanel
{
    internal PlanReviewCard(PendingApproval pending, RequestCardContext context)
        : this(pending.Respond, context)
    {
    }

    internal PlanReviewCard(Action<ApprovalDecision, PermissionMode?> respond, RequestCardContext context)
    {
        Spacing = 6;
        var labels = (UiText.Get("PlanFeedback"), UiText.Get("KeepPlanning"));
        var feedback = RequestCardParts.FeedbackRow(labels, message =>
        {
            RequestCardParts.Lock(this);
            var decision = new ApprovalDecision(false, Message: message);
            respond(decision, null);
        }, allowEmpty: true);
        Children.Add(feedback);
        if (context.AllowBypass)
        {
            var bypass = RequestCardParts.Action(UiText.Get("ApprovePlanBypass"), "danger");
            bypass.Click += async (_, _) =>
            {
                if (context.ConfirmBypass is not { } confirm || !await confirm())
                {
                    return;
                }

                Approve(respond, PermissionMode.BypassPermissions);
            };
            Children.Add(bypass);
        }

        var review = RequestCardParts.Action(UiText.Get("ApprovePlanReview"), string.Empty);
        review.Click += (_, _) => Approve(respond, PermissionMode.Manual);
        var edits = RequestCardParts.Action(UiText.Get("ApproveEdits"), "plan-accept");
        edits.Click += (_, _) => Approve(respond, PermissionMode.AcceptEdits);
        Children.Add(review);
        Children.Add(edits);
    }

    private void Approve(Action<ApprovalDecision, PermissionMode?> respond, PermissionMode mode)
    {
        RequestCardParts.Lock(this);
        var decision = new ApprovalDecision(true);
        respond(decision, mode);
    }
}
