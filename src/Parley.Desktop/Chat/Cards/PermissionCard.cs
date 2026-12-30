using Avalonia.Controls;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Blocks;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat.Cards;

internal sealed class PermissionCard : RequestCard
{
    internal PermissionCard(PendingApproval pending, RequestCardContext context)
    {
        var call = pending.Call;
        var kind = ToolClassifier.Classify(call.Name);
        var name = ToolClassifier.DisplayName(call.Name);
        var header = RequestCardParts.Header(ToolIcons.For(kind), UiText.Format("AllowToolQuestion", name), "warning");
        var summary = ToolSummary.Describe(call.Name, call.ArgumentsJson, context.Root);
        SetHeader(header);
        AddContent(RequestCardParts.Description(summary));
        AddContent(Preview(call, kind, context));
        var actions = RequestCardParts.Actions();
        var deny = RequestCardParts.Action(UiText.Get("Deny"), "danger");
        deny.Click += (_, _) => Respond(pending, new ApprovalDecision(false));
        actions.Children.Add(deny);
        var arguments = (call.Name, (string?)call.ArgumentsJson);
        if (context.AlwaysAllow is { } always && ToolAllowRuleSuggestion.Suggest(arguments, context.Root) is { } rule)
        {
            var remember = RequestCardParts.Action(UiText.Get("AlwaysAllow"), string.Empty);
            ToolTip.SetTip(remember, UiText.Format("AlwaysAllowRule", rule.Describe()));
            remember.Click += async (_, _) =>
            {
                RequestCardParts.Lock(this);
                await always(rule);
                pending.Respond(new ApprovalDecision(true));
            };
            actions.Children.Add(remember);
        }

        var allow = RequestCardParts.Action(UiText.Get("AllowOnce"), "primary");
        ToolTip.SetTip(allow, UiText.Get("AllowOnceHint"));
        allow.Click += (_, _) =>
        {
            RequestCardParts.Lock(this);
            pending.AllowOnce();
        };
        actions.Children.Add(allow);
        var feedback = RequestCardParts.FeedbackRow((UiText.Get("DenyFeedbackPlaceholder"), UiText.Get("DenyWithFeedback")),
            message => Respond(pending, new ApprovalDecision(false, Message: message)));
        SetActions(actions);
        AddContent(feedback);
    }

    private static Control Preview(ToolCall call, ToolKind kind, RequestCardContext context)
    {
        var input = ToolArguments.Parse(call.ArgumentsJson);
        switch (kind)
        {
            case ToolKind.Shell when input?.Text("command", "cmd") is { } command:
                return CodeBlockView.Create("$ " + command, "bash");
            case ToolKind.Edit or ToolKind.MultiEdit or ToolKind.Patch:
                var diffs = EditDiffSynthesizer.Synthesize(call.Name, call.ArgumentsJson);
                if (diffs.Count > 0)
                {
                    var list = new StackPanel { Spacing = 6 };
                    for (var index = 0; index < diffs.Count; index++)
                    {
                        var title = ToolText.Relative(diffs[index].Path, context.Root);
                        list.Children.Add(DiffView.Create(diffs[index].Diff, title));
                    }

                    return list;
                }
                break;
            case ToolKind.Write when input?.Text("content") is { } content:
                var path = input.Text("file_path", "path");
                return CodeBlockView.Create(ToolText.Truncate(content, ToolText.MaxOutput), ToolText.Language(path));
            case ToolKind.WebFetch when input?.Text("url") is { } url:
                return ChatMarkdown.Render($"<{url}>");
        }

        var json = input is { IsEmpty: false } ? input.Pretty() : call.ArgumentsJson;
        return CodeBlockView.Create(ToolText.Truncate(json, ToolText.MaxOutput), "json");
    }

    private void Respond(PendingApproval pending, ApprovalDecision decision)
    {
        RequestCardParts.Lock(this);
        pending.Respond(decision);
    }
}
