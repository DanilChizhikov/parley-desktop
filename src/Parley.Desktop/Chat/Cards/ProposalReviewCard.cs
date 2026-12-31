using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Parley.Desktop.Chat.Cards;

internal sealed class ProposalReviewCard
{
    private readonly Func<string, bool, bool> _submit;
    private readonly TextBox _comment = new() { PlaceholderText = "Reply with 2b or add a comment" };
    private readonly Button _finish = RequestCardParts.Action("Accept all", "plan-accept");

    internal ProposalRound Round { get; }
    internal ProposalReviewKey? Key { get; init; }
    internal StackPanel Body { get; } = new() { Spacing = 10 };
    internal StackPanel Footer { get; } = new() { Spacing = 6 };

    internal ProposalReviewCard(ProposalRound round, Func<string, bool, bool> submit, Action? discard = null)
    {
        Round = round;
        _submit = submit;
        var feedback = RequestCardParts.Action("Send feedback", "small");
        feedback.Click += (_, _) => Send(false);
        _comment.KeyDown += (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Enter)
                return;
            e.Handled = true;
            Send(false);
        };
        _finish.Click += (_, _) => Send(true);
        Footer.Children.Add(_comment);
        Footer.Children.Add(feedback);
        if (discard is not null)
        {
            var discardReview = RequestCardParts.Action("Discard plan review", string.Empty);
            discardReview.Click += (_, _) => discard();
            Footer.Children.Add(discardReview);
        }
        Footer.Children.Add(_finish);
        Refresh();
    }

    private void Send(bool finish)
    {
        if (!Footer.IsEnabled || finish && !Round.CanFinish)
            return;
        var comment = _comment.Text ?? string.Empty;
        if (Round.TryReply(comment))
        {
            _comment.Text = null;
            Refresh();
            return;
        }
        Footer.IsEnabled = false;
        Body.IsEnabled = false;
        var message = Round.Feedback(comment, finish);
        if (!_submit(message, finish))
        {
            Footer.IsEnabled = true;
            Body.IsEnabled = true;
            Refresh();
        }
    }

    private void Refresh()
    {
        Body.Children.Clear();
        var count = Round.Items.Count;
        var open = Round.Open;
        _finish.Content = open == 0 ? "View plan" : "Accept all";
        _finish.IsEnabled = Round.CanFinish;
        if (!Round.CanFinish)
            Body.Children.Add(RequestCardParts.Description($"At least {Round.Overflow} proposals exceeded the review limit. Existing open questions are retained; discard and restart with a smaller scope before finalizing."));
        var summary = $"{count - open} of {count} decided · {open} open";
        var status = RequestCardParts.Description(summary);
        Body.Children.Add(status);
        for (var index = 0; index < count; index++)
        {
            var item = Round.Items[index];
            var title = new TextBlock { Text = $"{index + 1}. {item.Title}", TextWrapping = TextWrapping.Wrap,
                FontWeight = FontWeight.SemiBold };
            Body.Children.Add(title);
            var reason = RequestCardParts.Description(item.Why);
            var explanation = new Expander { Header = "Why this approach?", Content = reason,
                HorizontalAlignment = HorizontalAlignment.Stretch };
            Body.Children.Add(explanation);
            if (item.Choice is { } chosen)
            {
                var answer = $"✓ {chosen}. {item.Option(chosen)}";
                var label = RequestCardParts.Description(answer);
                Body.Children.Add(label);
                var undo = RequestCardParts.Action("Undo", "small");
                undo.Click += (_, _) => Choose(item, null);
                Body.Children.Add(undo);
                continue;
            }
            for (var letter = 'A'; letter <= 'C'; letter++)
            {
                var option = letter;
                var text = new TextBlock { Text = $"{option}. {item.Option(option)}", TextWrapping = TextWrapping.Wrap };
                var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch };
                if (option == 'A')
                    button.Classes.Add("plan-accept");
                button.Click += (_, _) => Choose(item, option);
                Body.Children.Add(button);
            }
        }
    }

    private void Choose(Proposal item, char? choice)
    {
        item.Choice = choice;
        Refresh();
    }
}
