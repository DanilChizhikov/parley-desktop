using Avalonia.Controls;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Cards;

internal sealed class EnterPlanCard : RequestCard
{
    internal EnterPlanCard(PendingApproval pending)
    {
        SetHeader(RequestCardParts.Header(IconGeometry.Map, UiText.Get("EnterPlanTitle"), "plan"));
        AddContent(RequestCardParts.Description(UiText.Get("EnterPlanMessage")));
        var actions = RequestCardParts.Actions();
        var decline = RequestCardParts.Action(UiText.Get("EnterPlanDecline"), "quiet");
        decline.Click += (_, _) =>
        {
            RequestCardParts.Lock(this);
            pending.Respond(new ApprovalDecision(false));
        };
        var accept = RequestCardParts.Action(UiText.Get("EnterPlanAccept"), "primary");
        accept.Click += (_, _) =>
        {
            RequestCardParts.Lock(this);
            pending.Respond(new ApprovalDecision(true), PermissionMode.Plan);
        };
        actions.Children.Add(decline);
        actions.Children.Add(accept);
        SetActions(actions);
    }
}
