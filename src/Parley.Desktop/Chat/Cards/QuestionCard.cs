using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Cards;

internal sealed class QuestionCard : Grid
{
    private readonly Dictionary<ApprovalQuestion, Func<string[]>> _answers = [];
    private readonly Dictionary<int, Control> _pages = [];
    private readonly HashSet<int> _skipped = [];
    private readonly ScrollViewer _scroll = new();
    private readonly Button _submit;
    private readonly ApprovalForm _form;
    private readonly PendingApproval _pending;
    private readonly RequestCardContext _context;
    private int _page;

    internal QuestionCard(PendingApproval pending, ApprovalForm form, RequestCardContext context)
    {
        _pending = pending;
        _form = form;
        _context = context;
        RowDefinitions = new RowDefinitions("Auto,*");
        RowSpacing = 10;
        var label = UiText.Get("QuestionNeeded");
        var text = Typography.Text(label, "question-label");
        var badge = new Border { Child = text, CornerRadius = new CornerRadius(14), Padding = new Thickness(9, 3) };
        badge.Classes.Add("question-label");
        var marker = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(2) };
        marker.Classes.Add("question-marker");
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { marker, badge } };
        Children.Add(heading);
        var actions = RequestCardParts.Actions();
        actions.Margin = new Thickness(12, 8, 16, 14);
        var skipText = UiText.Get("QuestionSkip");
        var skip = RequestCardParts.Action(skipText, "question-skip");
        skip.Click += (_, _) => Move(true);
        _submit = RequestCardParts.Action(string.Empty, "primary");
        _submit.Click += (_, _) => Advance();
        actions.Children.Add(skip);
        actions.Children.Add(_submit);
        SetRow(actions, 1);
        var body = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { _scroll, actions } };
        var frame = new Border { Child = body, ClipToBounds = true, CornerRadius = new CornerRadius(14) };
        frame.Classes.Add("question-frame");
        SetRow(frame, 1);
        Children.Add(frame);
        ShowPage(0);
    }

    internal void Previous() => ShowPage(_page - 1);

    internal void Advance()
    {
        if (IsEnabled && _submit.IsEnabled)
        {
            Move(false);
        }
    }

    private void ShowPage(int page)
    {
        if (page < 0 || page >= _form.Questions.Count)
        {
            return;
        }

        _page = page;
        if (!_pages.TryGetValue(page, out var view))
        {
            view = Question(_form.Questions[page]);
            _pages[page] = view;
        }

        _scroll.Content = view;
        _scroll.Offset = default;
        var label = UiText.Get(page == _form.Questions.Count - 1 ? "QuestionSubmit" : "QuestionNext");
        var shortcut = OperatingSystem.IsMacOS() ? "⌘ ↵" : "Ctrl ↵";
        _submit.Content = $"{label}  {shortcut}";
        UpdateSubmit();
    }

    private Control Question(ApprovalQuestion question)
    {
        var block = new StackPanel();
        var prompt = new TextBlock { Text = question.Prompt, TextWrapping = TextWrapping.Wrap, FontSize = 13.5, LineHeight = 20 };
        var header = new DockPanel { Margin = new Thickness(16, 13, 12, 13) };
        if (_form.Questions.Count > 1)
        {
            var previousLabel = UiText.Get("QuestionPrevious");
            var nextLabel = UiText.Get("QuestionNext");
            var previous = LineIcon.CompactButton(IconGeometry.ChevronLeft, previousLabel);
            var next = LineIcon.CompactButton(IconGeometry.ChevronRight, nextLabel);
            previous.IsEnabled = _page > 0;
            next.IsEnabled = _page < _form.Questions.Count - 1;
            previous.Click += (_, _) => Previous();
            next.Click += (_, _) => ShowPage(_page + 1);
            var progress = UiText.Format("QuestionCount", _page + 1, _form.Questions.Count);
            var count = Typography.Text(progress, "small muted");
            var nav = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center, Children = { previous, count, next } };
            DockPanel.SetDock(nav, Dock.Right);
            header.Children.Add(nav);
            header.SizeChanged += (_, e) => DockPanel.SetDock(nav, e.NewSize.Width < 420 ? Dock.Top : Dock.Right);
        }

        header.Children.Add(prompt);
        var title = new Border { Child = header };
        title.Classes.Add("question-title");
        block.Children.Add(title);
        if (question.Multiple)
        {
            var hint = UiText.Get("SelectAllThatApply");
            var caption = Typography.Text(hint, "caption");
            caption.Margin = new Thickness(16, 8, 16, 0);
            block.Children.Add(caption);
        }

        if (question.Choices.Count == 0)
        {
            var text = new TextBox { PlaceholderText = UiText.Get("AnswerPrompt"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
            text.Margin = new Thickness(16, 12);
            text.TextChanged += (_, _) => UpdateSubmit();
            block.Children.Add(text);
            _answers[question] = () => string.IsNullOrWhiteSpace(text.Text) ? [] : [text.Text.Trim()];
            return block;
        }

        var preview = new ContentControl { IsVisible = false, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var options = new StackPanel();
        var choices = new List<(ToggleButton Button, string Label)>();
        var other = new TextBox { PlaceholderText = UiText.Get("OtherAnswer"), AcceptsReturn = true, IsVisible = false,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(48, 0, 16, 8) };
        var label = UiText.Get("QuestionOther");
        var customOption = new QuestionChoice(label, null, null);
        for (var index = 0; index <= question.Choices.Count; index++)
        {
            var custom = index == question.Choices.Count;
            var option = custom ? customOption : question.Choices[index];
            var toggle = Option(option, question.Multiple);
            toggle.IsCheckedChanged += (_, _) =>
            {
                if (!question.Multiple && toggle.IsChecked != true && !choices.Any(choice => choice.Button.IsChecked == true))
                {
                    toggle.IsChecked = true;
                    return;
                }

                if (toggle.IsChecked == true && !question.Multiple)
                {
                    for (var position = 0; position < choices.Count; position++)
                    {
                        if (!ReferenceEquals(choices[position].Button, toggle))
                        {
                            choices[position].Button.IsChecked = false;
                        }
                    }
                }

                if (custom)
                {
                    other.IsVisible = toggle.IsChecked == true;
                    if (other.IsVisible)
                    {
                        other.Focus();
                    }
                }

                ShowPreview(preview, option, toggle.IsChecked == true);
                UpdateSubmit();
            };
            toggle.PointerEntered += (_, _) => ShowPreview(preview, option, true);
            choices.Add((toggle, option.Label));
            options.Children.Add(toggle);
        }

        other.TextChanged += (_, _) => UpdateSubmit();
        block.Children.Add(options);
        block.Children.Add(other);
        block.Children.Add(preview);
        _answers[question] = () =>
        {
            var selected = choices.Take(question.Choices.Count).Where(choice => choice.Button.IsChecked == true)
                .Select(choice => choice.Label);
            if (choices[^1].Button.IsChecked != true)
            {
                return selected.ToArray();
            }

            return string.IsNullOrWhiteSpace(other.Text) ? [] : selected.Append(other.Text.Trim()).ToArray();
        };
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
        var indicator = new Border { Width = 19, Height = 19, CornerRadius = new CornerRadius(multiple ? 5 : 10),
            Child = check, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        indicator.Classes.Add("answer-indicator");
        indicator.Classes.Set("radio", !multiple);
        Grid.SetColumn(content, 1);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8,
            Children = { indicator, content } };
        var toggle = new ToggleButton { Content = row };
        toggle.IsCheckedChanged += (_, _) =>
        {
            var active = toggle.IsChecked == true;
            check.IsVisible = active && multiple;
            indicator.Classes.Set("chosen", active);
        };
        toggle.Classes.Add("option-toggle");
        return toggle;
    }

    private void ShowPreview(ContentControl host, QuestionChoice option, bool show)
    {
        if (string.IsNullOrWhiteSpace(option.Preview))
        {
            host.IsVisible = false;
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
        if (_answers.TryGetValue(_form.Questions[_page], out var read))
        {
            _submit.IsEnabled = read().Length > 0;
        }
    }

    private void Move(bool skip)
    {
        if (skip)
        {
            _skipped.Add(_page);
            _pages.Remove(_page);
            _answers.Remove(_form.Questions[_page]);
        }

        if (_page + 1 < _form.Questions.Count)
        {
            ShowPage(_page + 1);
            return;
        }

        var answers = new Dictionary<string, string[]>(StringComparer.Ordinal);
        for (var index = 0; index < _form.Questions.Count; index++)
        {
            var question = _form.Questions[index];
            if (_answers.TryGetValue(question, out var read) && read() is { Length: > 0 } values)
            {
                answers[question.Id] = values;
            }
            else if (!_skipped.Contains(index))
            {
                ShowPage(index);
                return;
            }
        }

        var decision = answers.Count == 0 ? new ApprovalDecision(false) : _form.Answer(answers);
        Respond(decision);
    }

    private void Respond(ApprovalDecision decision)
    {
        RequestCardParts.Lock(this);
        _pending.Respond(decision);
    }
}
