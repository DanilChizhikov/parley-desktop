using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Parley.Core;
using Parley.Desktop.Properties;
using System.Text.Json;

namespace Parley.Desktop.Chat;

internal sealed class ApprovalPanel : StackPanel
{
    private readonly List<(string Id, Func<string[]> Read)> _answers = [];
    private readonly TextBlock _error;

    internal ApprovalPanel(PendingApproval pending, bool allowBypass)
    {
        Spacing = 8;
        var call = pending.Call;
        var form = new ApprovalForm(call);
        var title = call.IsPlanReview ? UiText.Get("ReviewPlan") : UiText.Format("ApproveTool", call.Name);
        var titleBlock = new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        Children.Add(titleBlock);
        var questions = form.Questions;
        if (questions.Count == 0)
        {
            var detail = ApprovalText(call);
            Children.Add(detail);
        }

        for (var index = 0; index < questions.Count; index++)
        {
            AddQuestion(questions[index]);
        }

        _error = new TextBlock { Text = UiText.Get("AnswerRequired"), IsVisible = false };
        _error.Classes.Add("danger");
        Children.Add(_error);
        var actions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        var deny = new Button { Content = UiText.Get("Deny") };
        var approve = new Button { Content = UiText.Get(questions.Count == 0 ? "Approve" : "Answer") };
        deny.Classes.Add("quiet");
        approve.Classes.Add("primary");
        var feedback = new TextBox { PlaceholderText = UiText.Get("PlanFeedback"), IsVisible = call.IsPlanReview };
        Children.Add(feedback);
        deny.Content = UiText.Get(call.IsPlanReview ? "KeepPlanning" : "Deny");
        deny.Click += (_, _) => pending.Respond(new ApprovalDecision(false, Message: feedback.Text));
        approve.Click += (_, _) => Respond(pending, form);
        actions.Children.Add(deny);
        actions.Children.Add(approve);
        if (call.IsPlanReview)
        {
            var edits = new Button { Content = UiText.Get("ApproveEdits") };
            edits.Click += (_, _) =>
            {
                pending.Respond(new ApprovalDecision(true), PermissionMode.AcceptEdits);
                IsEnabled = false;
            };
            actions.Children.Add(edits);
            if (allowBypass)
            {
                var bypass = new Button { Content = UiText.Get("ApprovePlanBypass") };
                bypass.Click += (_, _) =>
                {
                    pending.Respond(new ApprovalDecision(true), PermissionMode.BypassPermissions);
                    IsEnabled = false;
                };
                actions.Children.Add(bypass);
            }
        }

        Children.Add(actions);
    }

    private void AddQuestion(ApprovalQuestion question)
    {
        var promptBlock = new TextBlock { Text = question.Prompt, TextWrapping = TextWrapping.Wrap };
        Children.Add(promptBlock);
        if (question.Choices.Count == 0)
        {
            var text = new TextBox { PlaceholderText = UiText.Get("AnswerPrompt") };
            Children.Add(text);
            _answers.Add((question.Id, () => string.IsNullOrWhiteSpace(text.Text) ? [] : [text.Text.Trim()]));
            return;
        }

        var other = new TextBox { PlaceholderText = UiText.Get("OtherAnswer") };
        var choices = new List<(ToggleButton Button, string Label)>();
        var group = Guid.NewGuid().ToString("N");
        for (var index = 0; index < question.Choices.Count; index++)
        {
            var option = question.Choices[index];
            ToggleButton choice = question.Multiple ? new CheckBox() : new RadioButton { GroupName = group };
            var label = new TextBlock { Text = option.Label, TextWrapping = TextWrapping.Wrap };
            var content = new StackPanel { Spacing = 2, Children = { label } };
            if (!string.IsNullOrWhiteSpace(option.Description))
            {
                var description = new TextBlock { Text = option.Description, TextWrapping = TextWrapping.Wrap };
                description.Classes.Add("muted");
                content.Children.Add(description);
            }

            choice.Content = content;
            var row = new StackPanel { Spacing = 4, Children = { choice } };
            if (!string.IsNullOrWhiteSpace(option.Preview))
            {
                var preview = ChatMarkdown.Render(option.Preview);
                row.Children.Add(new Expander { Header = UiText.Get("PreviewAnswer"), Content = preview });
            }

            Children.Add(row);
            choices.Add((choice, option.Label));
        }

        Children.Add(other);
        _answers.Add((question.Id, () =>
        {
            var selected = choices.Where(choice => choice.Button.IsChecked == true).Select(choice => choice.Label);
            if (string.IsNullOrWhiteSpace(other.Text))
            {
                return selected.ToArray();
            }

            var custom = other.Text.Trim();
            return question.Multiple ? selected.Append(custom).ToArray() : [custom];
        }));
    }

    private void Respond(PendingApproval pending, ApprovalForm form)
    {
        var answers = new Dictionary<string, string[]>(StringComparer.Ordinal);
        for (var index = 0; index < _answers.Count; index++)
        {
            var answer = _answers[index];
            var values = answer.Read();
            if (values.Length == 0)
            {
                _error.IsVisible = true;
                return;
            }

            answers[answer.Id] = values;
        }

        var decision = answers.Count == 0 ? new ApprovalDecision(true) : form.Answer(answers);
        pending.Respond(decision, pending.Call.IsPlanReview ? PermissionMode.Manual : null);
        IsEnabled = false;
    }

    private static Control ApprovalText(ToolCall call)
    {
        try
        {
            using var payload = JsonDocument.Parse(call.ArgumentsJson);
            var root = payload.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (call.IsPlanReview && ReadString(root, "plan") is { } plan)
                {
                    return ChatMarkdown.Render(plan);
                }

                var diff = ReadString(root, "patch") ?? ReadString(root, "diff");
                var command = ReadString(root, "command") ?? ReadString(root, "cmd");
                if ((diff ?? command) is { } preview)
                {
                    var content = ChatMarkdown.RenderCode(preview, diff is not null);
                    var arguments = ChatMarkdown.RenderCode(call.ArgumentsJson, false, "JSON");
                    var raw = new Expander { Header = UiText.Get("ToolArguments"), Content = arguments };
                    return new StackPanel { Spacing = 5, Children = { content, raw } };
                }
            }
        }
        catch (JsonException)
        {
        }

        return ChatMarkdown.RenderCode(call.ArgumentsJson, false, "JSON");
    }

    private static string? ReadString(JsonElement root, string key)
    {
        return root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }
}
