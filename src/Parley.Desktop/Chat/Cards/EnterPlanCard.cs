using Avalonia.Controls;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Cards;

internal sealed class EnterPlanCard : StackPanel
{
    internal EnterPlanCard(PendingApproval pending)
    {
        Spacing = 10;
        Children.Add(RequestCardParts.Header(IconGeometry.Map, UiText.Get("EnterPlanTitle"), "plan"));
        Children.Add(RequestCardParts.Description(UiText.Get("EnterPlanMessage")));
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
        Children.Add(actions);
    }
}
