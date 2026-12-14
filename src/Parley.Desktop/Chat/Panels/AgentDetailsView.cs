using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Blocks;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Panels;

internal static class AgentDetailsView
{
    internal static Control Create(AgentNode node, TranscriptContext context)
    {
        var panel = new StackPanel { Spacing = 10 };
        var badge = new Border { Child = Typography.Text(UiText.Get(node.StatusKey), string.Empty) };
        badge.Classes.Add("badge");
        badge.Classes.Add(node.Status switch
        {
            ToolRunStatus.Failed => "danger",
            ToolRunStatus.Running => "info",
            ToolRunStatus.Done => "success",
            _ => "warning",
        });
        var title = new SelectableTextBlock { Text = node.Title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var header = new StackPanel { Spacing = 6, Children = { badge, title } };
        badge.HorizontalAlignment = HorizontalAlignment.Left;
        panel.Children.Add(header);
        var meta = node.Id == AgentGraphBuilder.MainId
            ? UiText.Format("AgentSubagents", node.Type)
            : $"{node.Type} · {UiText.Format("AgentToolCalls", node.ToolCalls)}";
        panel.Children.Add(Typography.Text(meta, "caption"));
        AddField("AgentModelName", node.Model);
        AddField("AgentBranch", node.Branch);
        AddField("AgentLastActivity", node.LastTool);
        if (!string.IsNullOrWhiteSpace(node.Prompt))
        {
            panel.Children.Add(DetailParts.Section(UiText.Get("AgentPrompt")));
            panel.Children.Add(ChatMarkdown.Render(ToolText.Truncate(node.Prompt, ToolText.MaxOutput), context.OpenFile));
        }

        if (!string.IsNullOrWhiteSpace(node.Result))
        {
            panel.Children.Add(DetailParts.Section(UiText.Get("AgentResult")));
            var result = ChatMarkdown.Render(ToolText.Truncate(node.Result, ToolText.MaxOutput), context.OpenFile);
            var frame = new Border { Child = result, Padding = new Thickness(10, 8) };
            frame.Classes.Add("callout");
            frame.Classes.Add(node.Status == ToolRunStatus.Failed ? "danger" : "info");
            panel.Children.Add(frame);
        }

        panel.Children.Add(DetailParts.Section(UiText.Format("AgentActivityCount", node.ToolCalls)));
        if (node.Activity.Count == 0)
        {
            panel.Children.Add(Typography.Text(UiText.Get("AgentNoActivity"), "muted small"));
        }

        for (var index = 0; index < node.Activity.Count; index++)
        {
            var line = node.Activity[index];
            panel.Children.Add(Step(line, context));
        }

        return panel;

        void AddField(string key, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            var label = UiText.Get(key);
            var field = Typography.Text($"{label}   {value}", "path");
            field.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(field);
        }
    }

    private static Control Step(ChatLine line, TranscriptContext context)
    {
        if (line.Tool is { } call)
        {
            var kind = ToolClassifier.Classify(call.Name);
            var icon = new LineIcon { Data = call.Status == ToolRunStatus.Failed ? IconGeometry.CircleX : ToolIcons.For(kind), Width = 13, Height = 13 };
            icon.Classes.Add(call.Status == ToolRunStatus.Failed ? "danger" : "muted");
            var name = new TextBlock { Text = ToolClassifier.DisplayName(call.Name), FontWeight = FontWeight.Medium, FontSize = Typography.Small };
            var summary = Typography.Text(ToolSummary.Describe(call.Name, call.Arguments.ToString(), context.Root), "small muted");
            summary.TextTrimming = TextTrimming.CharacterEllipsis;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), ColumnSpacing = 6, Children = { icon, name, summary } };
            Grid.SetColumn(name, 1);
            Grid.SetColumn(summary, 2);
            return row;
        }

        var text = ToolText.Line(line.Content.ToString(), 600);
        var block = Typography.Text(text, "small muted");
        block.TextWrapping = TextWrapping.Wrap;
        return block;
    }
}
