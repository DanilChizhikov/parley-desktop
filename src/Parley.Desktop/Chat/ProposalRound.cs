using System.Text;
using System.Text.Json;

namespace Parley.Desktop.Chat;

internal sealed class ProposalRound
{
    private const string Marker = "```parley-proposals";

    internal IReadOnlyList<Proposal> Items { get; }
    internal int Open => Items.Count(item => item.Choice is null);

    private ProposalRound(Proposal[] items) => Items = items;

    internal static ProposalRound? Parse(string text, ProposalRound? previous)
    {
        var content = text.Trim();
        if (content.Length > 65536 || !content.StartsWith(Marker, StringComparison.Ordinal) ||
            !content.EndsWith("```", StringComparison.Ordinal) || content.Length <= Marker.Length + 3)
            return null;

        try
        {
            var json = content[Marker.Length..^3];
            var items = JsonSerializer.Deserialize<Proposal[]>(json, JsonSerializerOptions.Web);
            if (items is not { Length: > 0 and <= 12 })
                return null;
            var titles = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < items.Length; i++)
            {
                var item = items[i];
                if (item is null || !item.Valid || !titles.Add(item.Title))
                    return null;
                var prior = previous?.Items.FirstOrDefault(other => other.Title == item.Title);
                if (prior is not null && prior.A == item.A && prior.B == item.B && prior.C == item.C && prior.Why == item.Why)
                    item.Choice = prior.Choice;
            }
            if (previous is not null)
            {
                var missing = previous.Items.Where(item => item.Choice is null && !titles.Contains(item.Title));
                items = items.Concat(missing).Take(24).ToArray();
            }
            return new ProposalRound(items);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal bool TryReply(string reply)
    {
        var text = reply.Trim();
        if (text.Length is < 2 or > 3 || !int.TryParse(text.AsSpan(0, text.Length - 1), out var number) ||
            number < 1 || number > Items.Count)
            return false;
        var choice = char.ToUpperInvariant(text[^1]);
        if (choice is not ('A' or 'B' or 'C'))
            return false;
        Items[number - 1].Choice = choice;
        return true;
    }

    internal string Feedback(string comment, bool finish)
    {
        var message = new StringBuilder(finish
            ? "Prepare the final plan for separate review. Stay in Plan mode."
            : "Revise the proposals in Plan mode. Keep all open questions and accepted decisions.");
        for (var i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            if (finish)
                item.Choice ??= 'A';
            var choice = item.Choice is { } letter ? $"{letter}. {item.Option(letter)}" : "open";
            message.Append($"\n{i + 1}. {item.Title} — {choice}");
        }
        if (!string.IsNullOrWhiteSpace(comment))
            message.Append($"\nFeedback: {comment}");
        return message.ToString();
    }
}
