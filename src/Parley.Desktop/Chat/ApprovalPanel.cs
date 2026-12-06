using Avalonia.Controls;
using Avalonia.Media;
using Parley.Core;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat;

internal sealed class ApprovalPanel : StackPanel
{
    private readonly List<(string Id, Func<string[]> Read)> _answers = [];
    private readonly TextBlock _error;

    internal ApprovalPanel(PendingApproval pending)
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
            var detailBox = new TextBox { Text = detail, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 104 };
            Children.Add(detailBox);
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
        }

        Children.Add(actions);
    }

    private void AddQuestion(ApprovalQuestion question)
    {
        var promptBlock = new TextBlock { Text = question.Prompt, TextWrapping = TextWrapping.Wrap };
        Children.Add(promptBlock);
        if (question.Options.Count == 0)
        {
            var text = new TextBox { PlaceholderText = UiText.Get("AnswerPrompt") };
            Children.Add(text);
            _answers.Add((question.Id, () => string.IsNullOrWhiteSpace(text.Text) ? [] : [text.Text.Trim()]));
            return;
        }

        var other = new TextBox { PlaceholderText = UiText.Get("OtherAnswer") };
        if (!question.Multiple)
        {
            var options = new ComboBox { ItemsSource = question.Options, PlaceholderText = UiText.Get("AnswerPrompt") };
            Children.Add(options);
            Children.Add(other);
            _answers.Add((question.Id, () => !string.IsNullOrWhiteSpace(other.Text) ? [other.Text.Trim()] :
                options.SelectedItem is string selected ? [selected] : []));
            return;
        }

        var choices = new List<CheckBox>();
        for (var index = 0; index < question.Options.Count; index++)
        {
            var choice = new CheckBox { Content = question.Options[index] };
            Children.Add(choice);
            choices.Add(choice);
        }

        Children.Add(other);
        _answers.Add((question.Id, () =>
        {
            var selected = choices.Where(choice => choice.IsChecked == true).Select(choice => (string)choice.Content!);
            return string.IsNullOrWhiteSpace(other.Text) ? selected.ToArray() : selected.Append(other.Text.Trim()).ToArray();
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

    private static string ApprovalText(ToolCall call)
    {
        if (call.IsPlanReview)
        {
            try
            {
                using var payload = System.Text.Json.JsonDocument.Parse(call.ArgumentsJson);
                if (payload.RootElement.TryGetProperty("plan", out var plan) &&
                    plan.ValueKind == System.Text.Json.JsonValueKind.String && plan.GetString() is { } text)
                {
                    return text;
                }
            }
            catch (System.Text.Json.JsonException)
            {
            }
        }

        return call.ArgumentsJson;
    }
}
