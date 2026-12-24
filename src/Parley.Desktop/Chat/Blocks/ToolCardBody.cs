using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Blocks;

internal static class ToolCardBody
{
    internal static Control Build(ChatToolCall call, TranscriptContext context)
    {
        var body = new StackPanel { Spacing = 8 };
        var kind = ToolClassifier.Classify(call.Name);
        var arguments = call.Arguments.ToString();
        var input = ToolArguments.Parse(arguments);
        var finished = call.Status != ToolRunStatus.Running;
        var failed = call.Status == ToolRunStatus.Failed;
        switch (kind)
        {
            case ToolKind.Shell:
                var command = input?.Text("command", "cmd") ?? arguments;
                body.Children.Add(CodeBlockView.Create("$ " + command, "bash"));
                AddOutput(body, call, "text");
                break;
            case ToolKind.Edit or ToolKind.MultiEdit or ToolKind.Patch:
                AddDiffs(body, call, context);
                AddError(body, call);
                break;
            case ToolKind.Write:
                var path = input?.Text("file_path", "path");
                var content = input?.Text("content", "text") ?? string.Empty;
                var preview = ToolText.Truncate(content, ToolText.MaxOutput);
                body.Children.Add(CodeBlockView.Create(preview, ToolText.Language(path)));
                AddError(body, call);
                break;
            case ToolKind.Read:
                AddOutput(body, call, ToolText.Language(input?.Text("file_path", "path")));
                break;
            case ToolKind.Todo:
                var todos = ReadTodos(input);
                body.Children.Add(TodoListView.Create(todos));
                break;
            case ToolKind.PlanExit:
                AddMarkdown(body, input?.Text("plan"), context);
                AddResult(body, call, context);
                break;
            case ToolKind.Question or ToolKind.Agent or ToolKind.Delegate:
                if (kind != ToolKind.Question && input?.Text("prompt") is { } prompt)
                {
                    body.Children.Add(Section(UiText.Get("AgentPrompt"), ChatMarkdown.Render(ToolText.Truncate(prompt, ToolText.MaxOutput), context.OpenFile)));
                }

                AddChildren(body, call, context);
                AddResult(body, call, context);
                if (!finished)
                {
                    body.Children.Add(Typography.Text(UiText.Get("ToolRunning"), "muted small"));
                }
                break;
            default:
                if (input is { IsEmpty: false })
                {
                    body.Children.Add(CodeBlockView.Create(ToolText.Truncate(input.Pretty(), ToolText.MaxOutput), "json"));
                }
                else if (input is null && !string.IsNullOrWhiteSpace(arguments))
                {
                    var partial = finished ? arguments : UiText.Get("ToolPreparing");
                    body.Children.Add(CodeBlockView.Create(ToolText.Truncate(partial, ToolText.MaxOutput), "text"));
                }

                AddOutput(body, call, "text");
                break;
        }

        if (failed && body.Children.Count == 0)
        {
            AddError(body, call);
        }

        return body;
    }

    private static IReadOnlyList<ChatTodo> ReadTodos(ToolArguments? input)
    {
        if (input is null)
        {
            return [];
        }

        var items = input.Items("todos");
        if (items.Count == 0)
        {
            items = input.Items("plan");
        }

        var todos = new List<ChatTodo>();
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            var text = item.Text("content", "step");
            if (!string.IsNullOrWhiteSpace(text))
            {
                var status = ChatTodo.ReadStatus(item.Text("status"));
                todos.Add(new ChatTodo(text, status, item.Text("activeForm")));
            }
        }

        return todos;
    }

    private static void AddDiffs(StackPanel body, ChatToolCall call, TranscriptContext context)
    {
        var arguments = call.Arguments.ToString();
        var diffs = EditDiffSynthesizer.Synthesize(call.Name, arguments);
        for (var index = 0; index < diffs.Count; index++)
        {
            var (path, diff) = diffs[index];
            var title = ToolText.Relative(path, context.Root);
            Action? open = path is not null && context.OpenFile is { } openFile ? () => openFile(new ChatFileLink(path, 1)) : null;
            body.Children.Add(DiffView.Create(diff, title, open));
        }

        if (diffs.Count == 0 && UnifiedDiffParser.LooksLikeDiff(call.Result))
        {
            var path = ToolArguments.Parse(arguments)?.Text("file_path", "path");
            var title = ToolText.Relative(path, context.Root);
            var parsed = UnifiedDiffParser.Parse(call.Result);
            body.Children.Add(DiffView.Create(parsed, title));
            return;
        }

        if (diffs.Count == 0 && !string.IsNullOrWhiteSpace(arguments) && ToolArguments.Parse(arguments) is { IsEmpty: false } input)
        {
            body.Children.Add(CodeBlockView.Create(ToolText.Truncate(input.Pretty(), ToolText.MaxOutput), "json"));
        }
    }

    private static void AddOutput(StackPanel body, ChatToolCall call, string language)
    {
        var finished = call.Status != ToolRunStatus.Running;
        if (call.Result is null && !finished)
        {
            body.Children.Add(Typography.Text(UiText.Get("ToolRunning"), "muted small"));
            return;
        }

        var failed = call.Status == ToolRunStatus.Failed;
        var content = ToolResultContent.Parse(call.Result);
        if (call.GalleryImages || content.Images.Count > 0)
        {
            if (content.Text.Length > 0)
            {
                body.Children.Add(CodeBlockView.Create(ToolText.Truncate(content.Text, ToolText.MaxOutput), failed ? null : language, failed));
            }

            var gallery = Typography.Text(UiText.Get("ChatImagesInGallery"), "muted small");
            body.Children.Add(gallery);
            return;
        }

        if (!failed && UnifiedDiffParser.LooksLikeDiff(call.Result))
        {
            var parsed = UnifiedDiffParser.Parse(call.Result);
            body.Children.Add(DiffView.Create(parsed, null));
            return;
        }

        var output = ToolText.Output(call.Result, finished);
        body.Children.Add(CodeBlockView.Create(output, failed ? null : language, failed));
    }

    private static void AddError(StackPanel body, ChatToolCall call)
    {
        if (call.Status == ToolRunStatus.Failed && !string.IsNullOrEmpty(call.Result))
        {
            var output = ToolResultContent.Parse(call.Result);
            var text = output.Images.Count == 0 ? call.Result : output.Text;
            var summary = string.IsNullOrWhiteSpace(text) ? UiText.Get("ChatImagesInGallery") : ToolText.Truncate(text, 2000);
            var error = CodeBlockView.Plain(summary, error: true);
            var frame = new Border { Child = error, Padding = new Thickness(12, 8) };
            frame.Classes.Add("notice");
            frame.Classes.Add("danger");
            body.Children.Add(frame);
        }
    }

    private static void AddMarkdown(StackPanel body, string? markdown, TranscriptContext context)
    {
        if (!string.IsNullOrWhiteSpace(markdown))
        {
            body.Children.Add(ChatMarkdown.Render(markdown, context.OpenFile));
        }
    }

    private static void AddResult(StackPanel body, ChatToolCall call, TranscriptContext context)
    {
        if (string.IsNullOrEmpty(call.Result))
        {
            return;
        }

        if (call.Status == ToolRunStatus.Failed)
        {
            AddError(body, call);
            return;
        }

        var result = ToolResultContent.Parse(call.Result);
        var text = result.Images.Count > 0 ? result.Text : call.Result;
        var preview = ToolText.Truncate(text, ToolText.MaxOutput * 2);
        var markdown = ChatMarkdown.Render(preview, context.OpenFile);
        body.Children.Add(Section(UiText.Get("AgentResult"), markdown));
    }

    private static void AddChildren(StackPanel body, ChatToolCall call, TranscriptContext context)
    {
        if (call.Children.Count == 0)
        {
            return;
        }

        var children = new StackPanel { Spacing = 2 };
        for (var index = 0; index < call.Children.Count; index++)
        {
            var view = new ChatMessageView(call.Children[index], context);
            children.Children.Add(view);
        }

        var frame = new Border { Child = children, Padding = new Thickness(10, 4, 0, 4) };
        frame.Classes.Add("subagent-activity");
        body.Children.Add(Section(UiText.Get("AgentActivity"), frame));
    }

    private static Control Section(string title, Control content)
    {
        var heading = Typography.Text(title, "section-label");
        return new StackPanel { Spacing = 6, Children = { heading, content } };
    }
}
