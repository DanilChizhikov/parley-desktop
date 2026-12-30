using MailKit;
using MailKit.Search;
using MimeKit;

namespace Parley.Desktop.PersonalDot.Transport;

internal static class DotMailboxReader
{
    internal static async Task<DotPollResult> ReadAsync(IMailFolder inbox, DotPollRequest request, CancellationToken token)
    {
        await inbox.OpenAsync(FolderAccess.ReadOnly, token).ConfigureAwait(false);
        var validity = inbox.UidValidity;
        var nextUid = inbox.UidNext?.Id ?? 0;
        if (validity == 0 || nextUid == 0)
        {
            return new DotPollResult { Error = "The mail server did not provide a safe UID cursor." };
        }

        var cursor = DotMailCursor.Start(request.Cursor, validity, nextUid);
        var end = cursor.End(nextUid);
        if (end <= cursor.LastUid)
        {
            return new DotPollResult { Cursor = cursor.ToString() };
        }

        var requested = new UniqueId[checked((int)(end - cursor.LastUid))];
        for (var index = 0; index < requested.Length; index++)
        {
            requested[index] = new UniqueId(validity, cursor.LastUid + 1 + (uint)index);
        }

        var from = SearchQuery.FromContains(request.Settings.Recipient);
        var scope = SearchQuery.Uids(requested);
        var query = scope.And(from);
        var matched = await inbox.SearchAsync(query, token).ConfigureAwait(false);
        var candidates = matched.Where(uid => uid.Id > cursor.LastUid && uid.Id <= end)
            .Select(uid => uid.Id).Distinct().OrderBy(uid => uid).Select(uid => new UniqueId(validity, uid)).ToArray();
        var fields = MessageSummaryItems.UniqueId | MessageSummaryItems.Size | MessageSummaryItems.InternalDate;
        var fetch = new FetchRequest(fields);
        IList<IMessageSummary> summaries = candidates.Length == 0 ? [] : await inbox.FetchAsync(candidates, fetch, token).ConfigureAwait(false);
        var candidateIds = candidates.Select(uid => uid.Id).ToHashSet();
        var messages = new List<DotIncomingMail>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var skipped = false;
        foreach (var summary in summaries.Where(item => candidateIds.Contains(item.UniqueId.Id))
                     .GroupBy(item => item.UniqueId.Id).Select(group => group.First()).OrderBy(item => item.UniqueId.Id))
        {
            token.ThrowIfCancellationRequested();
            if (summary.Size is not > 0 or > DotMimeCodec.MaximumMessageBytes)
            {
                skipped = true;
                continue;
            }

            try
            {
                using var stream = await inbox.GetStreamAsync(summary.UniqueId, 0, DotMimeCodec.MaximumMessageBytes + 1, token).ConfigureAwait(false);
                if (stream.Length > DotMimeCodec.MaximumMessageBytes || stream.Length != summary.Size)
                {
                    skipped = true;
                    continue;
                }

                var options = ParserOptions.Default.Clone();
                options.MaxMimeDepth = 32;
                options.MaxAddressGroupDepth = 8;
                using var message = await MimeMessage.LoadAsync(options, stream, token).ConfigureAwait(false);
                var received = summary.InternalDate ?? DateTimeOffset.UtcNow;
                var mapped = DotMimeCodec.Read(message, received, token);
                if (mapped is null || !SameAddress(mapped.From, request.Settings.Recipient))
                {
                    skipped = true;
                    continue;
                }

                if (seen.Add(mapped.MessageId))
                {
                    messages.Add(mapped);
                }
            }
            catch (MessageNotFoundException)
            {
                skipped = true;
            }
            catch (FormatException)
            {
                skipped = true;
            }
        }

        token.ThrowIfCancellationRequested();
        if (inbox.UidValidity != validity)
        {
            return new DotPollResult { Error = "The mailbox UID identity changed during polling; try again." };
        }

        var next = new DotMailCursor(validity, end);
        return new DotPollResult
        {
            Messages = messages,
            Cursor = next.ToString(),
            Error = skipped ? "Some messages were unavailable, malformed, or exceeded the mail size limit." : null
        };
    }

    private static bool SameAddress(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
