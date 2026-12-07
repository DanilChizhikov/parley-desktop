using Avalonia.Controls;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Cards;

internal sealed class DelegateCard : StackPanel
{
    internal DelegateCard(PendingApproval pending, RequestCardContext context)
    {
        Spacing = 10;
        var input = ToolArguments.Parse(pending.Call.ArgumentsJson);
        var role = input?.Text("role") ?? "agent";
        Children.Add(RequestCardParts.Header(IconGeometry.Bot, UiText.Format("ApproveDelegation", role), "plan"));
        if (input?.Text("prompt", "task") is { } prompt)
        {
            var markdown = ChatMarkdown.Render(ToolText.Truncate(prompt, ToolText.MaxOutput), context.OpenFile);
            var scroller = new ScrollViewer { Content = markdown, MaxHeight = 220 };
            var frame = new Border { Child = scroller, Padding = new Avalonia.Thickness(12, 8) };
            frame.Classes.Add("callout");
            Children.Add(frame);
        }

        var actions = RequestCardParts.Actions();
        var deny = RequestCardParts.Action(UiText.Get("Deny"), "danger");
        deny.Click += (_, _) =>
        {
            RequestCardParts.Lock(this);
            pending.Respond(new ApprovalDecision(false));
        };
        var run = RequestCardParts.Action(UiText.Get("ApproveAndRun"), "primary");
        run.Click += (_, _) =>
        {
            RequestCardParts.Lock(this);
            pending.Respond(new ApprovalDecision(true));
        };
        actions.Children.Add(deny);
        actions.Children.Add(run);
        Children.Add(actions);
    }
}
