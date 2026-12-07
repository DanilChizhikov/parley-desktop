using Avalonia;
using Avalonia.Controls;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Cards;

internal sealed class PlanReviewCard : StackPanel
{
    internal PlanReviewCard(PendingApproval pending, RequestCardContext context)
    {
        Spacing = 10;
        Children.Add(RequestCardParts.Header(IconGeometry.Map, UiText.Get("ReviewPlan"), "plan"));
        var plan = ToolArguments.Parse(pending.Call.ArgumentsJson)?.Text("plan") ?? pending.Call.ArgumentsJson;
        var markdown = ChatMarkdown.Render(plan, context.OpenFile);
        var scroller = new ScrollViewer { Content = markdown, MaxHeight = 280, Padding = new Thickness(0, 0, 8, 0) };
        var frame = new Border { Child = scroller, Padding = new Thickness(12, 10) };
        frame.Classes.Add("callout");
        frame.Classes.Add("plan");
        Children.Add(frame);
        var actions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        if (context.AllowBypass)
        {
            var bypass = RequestCardParts.Action(UiText.Get("ApprovePlanBypass"), "danger");
            bypass.Click += async (_, _) =>
            {
                if (context.ConfirmBypass is { } confirm && !await confirm())
                {
                    return;
                }

                Approve(pending, PermissionMode.BypassPermissions);
            };
            actions.Children.Add(bypass);
        }

        var review = RequestCardParts.Action(UiText.Get("ApprovePlanReview"), string.Empty);
        review.Click += (_, _) => Approve(pending, PermissionMode.Manual);
        var edits = RequestCardParts.Action(UiText.Get("ApproveEdits"), "primary");
        edits.Click += (_, _) => Approve(pending, PermissionMode.AcceptEdits);
        actions.Children.Add(review);
        actions.Children.Add(edits);
        Children.Add(actions);
        var feedback = RequestCardParts.FeedbackRow((UiText.Get("PlanFeedback"), UiText.Get("KeepPlanning")), message =>
        {
            RequestCardParts.Lock(this);
            pending.Respond(new ApprovalDecision(false, Message: message));
        }, allowEmpty: true);
        Children.Add(feedback);
    }

    private void Approve(PendingApproval pending, PermissionMode mode)
    {
        RequestCardParts.Lock(this);
        pending.Respond(new ApprovalDecision(true), mode);
    }
}
