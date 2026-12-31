using System.Text;
using System.Text.Json;

namespace Parley.Desktop.Chat;

internal sealed class ProposalRound
{
    private const string Marker = "```parley-proposals";
    private const int MaximumRetained = 24;

    internal IReadOnlyList<Proposal> Items { get; }
    internal int Open => Items.Count(item => item.Choice is null);
    internal int Overflow { get; }
    internal bool CanFinish => Overflow == 0;

    private ProposalRound(Proposal[] items, int overflow)
    {
        Items = items;
        Overflow = overflow;
    }

    internal ProposalRound WithOverflow(int overflow) => overflow <= Overflow ? this : new ProposalRound(Items.ToArray(), overflow);

    internal static bool LooksLikeProposal(string text) => text.Contains(Marker, StringComparison.Ordinal);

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
            var overflow = previous?.Overflow ?? 0;
            if (previous is not null)
            {
                var previousOpen = previous.Items.Where(item => item.Choice is null).Select(item => item.Title).ToHashSet(StringComparer.Ordinal);
                var missing = previous.Items.Where(item => item.Choice is null && !titles.Contains(item.Title)).ToArray();
                if (items.Length + missing.Length > MaximumRetained)
                {
                    var retained = items.Where(item => previousOpen.Contains(item.Title)).Concat(missing).ToArray();
                    var additions = items.Where(item => !previousOpen.Contains(item.Title)).ToArray();
                    var capacity = MaximumRetained - retained.Length;
                    overflow = Math.Max(overflow, additions.Length - capacity);
                    items = retained.Concat(additions.Take(capacity)).ToArray();
                }
                else
                {
                    items = items.Concat(missing).ToArray();
                }
            }
            return new ProposalRound(items, overflow);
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
        if (finish && !CanFinish)
            throw new InvalidOperationException("Proposal overflow must be resolved by restarting the review before finalizing.");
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
        if (Overflow > 0)
            message.Append($"\nAt least {Overflow} proposals exceeded the bounded review. Do not finalize; retain all questions and ask the user to restart with smaller scope.");
        if (!string.IsNullOrWhiteSpace(comment))
            message.Append($"\nFeedback: {comment}");
        return message.ToString();
    }
}
