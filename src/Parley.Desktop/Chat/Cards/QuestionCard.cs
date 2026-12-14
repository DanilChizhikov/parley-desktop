using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Cards;

internal sealed class QuestionCard : RequestCard
{
    private readonly List<(ApprovalQuestion Question, Func<string[]> Read)> _answers = [];
    private readonly Button _submit;
    private readonly ApprovalForm _form;
    private readonly PendingApproval _pending;
    private readonly RequestCardContext _context;

    internal QuestionCard(PendingApproval pending, ApprovalForm form, RequestCardContext context)
    {
        _pending = pending;
        _form = form;
        _context = context;
        SetHeader(RequestCardParts.Header(IconGeometry.MessageSquareText, UiText.Get("QuestionsTitle"), "warning"));
        for (var index = 0; index < form.Questions.Count; index++)
        {
            var question = Question(form.Questions[index]);
            AddContent(question);
        }

        var actions = RequestCardParts.Actions();
        var dismiss = RequestCardParts.Action(UiText.Get("Dismiss"), "quiet");
        dismiss.Click += (_, _) => Respond(new ApprovalDecision(false));
        _submit = RequestCardParts.Action(UiText.Get(form.Questions.Count > 1 ? "SubmitAnswers" : "Answer"), "primary");
        _submit.Click += (_, _) => Submit();
        actions.Children.Add(dismiss);
        actions.Children.Add(_submit);
        SetActions(actions);
        var feedback = RequestCardParts.FeedbackRow((UiText.Get("ReplyInsteadPlaceholder"), UiText.Get("SendReply")),
            message => Respond(new ApprovalDecision(false, Message: message)));
        AddContent(feedback);
        UpdateSubmit();
    }

    private Control Question(ApprovalQuestion question)
    {
        var block = new StackPanel { Spacing = 6 };
        var prompt = new TextBlock { Text = question.Prompt, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.Medium };
        block.Children.Add(prompt);
        if (question.Multiple)
        {
            block.Children.Add(Typography.Text(UiText.Get("SelectAllThatApply"), "caption"));
        }

        if (question.Choices.Count == 0)
        {
            var text = new TextBox { PlaceholderText = UiText.Get("AnswerPrompt"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
            text.TextChanged += (_, _) => UpdateSubmit();
            block.Children.Add(text);
            _answers.Add((question, () => string.IsNullOrWhiteSpace(text.Text) ? [] : [text.Text.Trim()]));
            return block;
        }

        var preview = new ContentControl { IsVisible = false, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var options = new StackPanel { Spacing = 4 };
        var choices = new List<(ToggleButton Button, string Label)>();
        var other = new TextBox { PlaceholderText = UiText.Get("OtherAnswer") };
        other.Classes.Add("compact");
        for (var index = 0; index < question.Choices.Count; index++)
        {
            var option = question.Choices[index];
            var toggle = Option(option, question.Multiple);
            toggle.IsCheckedChanged += (_, _) =>
            {
                if (toggle.IsChecked == true && !question.Multiple)
                {
                    for (var position = 0; position < choices.Count; position++)
                    {
                        if (!ReferenceEquals(choices[position].Button, toggle))
                        {
                            choices[position].Button.IsChecked = false;
                        }
                    }

                    other.Text = null;
                }

                ShowPreview(preview, option, toggle.IsChecked == true);
                UpdateSubmit();
            };
            toggle.PointerEntered += (_, _) => ShowPreview(preview, option, true);
            choices.Add((toggle, option.Label));
            options.Children.Add(toggle);
        }

        other.TextChanged += (_, _) =>
        {
            if (!question.Multiple && !string.IsNullOrWhiteSpace(other.Text))
            {
                for (var position = 0; position < choices.Count; position++)
                {
                    choices[position].Button.IsChecked = false;
                }
            }

            UpdateSubmit();
        };
        block.Children.Add(options);
        block.Children.Add(other);
        block.Children.Add(preview);
        _answers.Add((question, () =>
        {
            var selected = choices.Where(choice => choice.Button.IsChecked == true).Select(choice => choice.Label);
            if (string.IsNullOrWhiteSpace(other.Text))
            {
                return selected.ToArray();
            }

            var custom = other.Text.Trim();
            return question.Multiple ? selected.Append(custom).ToArray() : [custom];
        }));
        return block;
    }

    private static ToggleButton Option(QuestionChoice option, bool multiple)
    {
        var label = new TextBlock { Text = option.Label, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.Medium };
        var content = new StackPanel { Spacing = 2, Children = { label } };
        if (!string.IsNullOrWhiteSpace(option.Description))
        {
            var description = new TextBlock { Text = option.Description, TextWrapping = TextWrapping.Wrap };
            description.Classes.Add("muted");
            description.Classes.Add("small");
            content.Children.Add(description);
        }

        var check = new LineIcon { Data = IconGeometry.Check, Width = 12, Height = 12, IsVisible = false };
        var indicator = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(multiple ? 4 : 8),
            Child = check, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        indicator.Classes.Add("answer-indicator");
        Grid.SetColumn(content, 1);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8,
            Children = { indicator, content } };
        var toggle = new ToggleButton { Content = row };
        toggle.IsCheckedChanged += (_, _) => check.IsVisible = toggle.IsChecked == true;
        toggle.Classes.Add("option-toggle");
        return toggle;
    }

    private void ShowPreview(ContentControl host, QuestionChoice option, bool show)
    {
        if (string.IsNullOrWhiteSpace(option.Preview))
        {
            return;
        }

        host.IsVisible = show;
        if (show)
        {
            var markdown = ChatMarkdown.Render(option.Preview, _context.OpenFile);
            var frame = new Border { Child = markdown, Padding = new Thickness(12, 8) };
            frame.Classes.Add("callout");
            host.Content = frame;
        }
    }

    private void UpdateSubmit()
    {
        var missing = _answers.Where(answer => answer.Read().Length == 0).Select(answer => answer.Question.Prompt).FirstOrDefault();
        _submit.IsEnabled = missing is null;
        ToolTip.SetTip(_submit, missing is null ? null : UiText.Format("AnswerFirst", missing));
    }

    private void Submit()
    {
        var answers = new Dictionary<string, string[]>(StringComparer.Ordinal);
        for (var index = 0; index < _answers.Count; index++)
        {
            var values = _answers[index].Read();
            if (values.Length == 0)
            {
                UpdateSubmit();
                return;
            }

            answers[_answers[index].Question.Id] = values;
        }

        var decision = _form.Answer(answers);
        Respond(decision);
    }

    private void Respond(ApprovalDecision decision)
    {
        RequestCardParts.Lock(this);
        _pending.Respond(decision);
    }
}
