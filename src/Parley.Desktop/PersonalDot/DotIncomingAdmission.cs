namespace Parley.Desktop.PersonalDot;

internal static class DotIncomingAdmission
{
    internal static DotWorkspaceState Apply(DotWorkspaceState state, IReadOnlyList<DotIncomingMail> messages, CancellationToken token)
    {
        var identity = DotWorkspaceRules.Identity(state.Settings);
        var sorted = messages.OrderBy(mail => mail.ReceivedAt).ToArray();
        for (var i = 0; i < sorted.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var mail = sorted[i];
            if (!DotWorkspaceRules.ValidMessageId(mail.MessageId) || Admitted(state, identity, mail.MessageId))
                continue;
            var prior = state.Quarantine.SingleOrDefault(item => item.MailboxIdentity == identity && item.MessageId == mail.MessageId);
            if (prior is not null && !mail.Authenticated)
                continue;
            if (!DotWorkspaceRules.ValidIncoming(mail) || !DotWorkspaceRules.SameAddress(mail.From, state.Settings.Recipient))
            {
                if (prior is null)
                    state = Quarantine(state, mail, new QuarantineBinding(identity, "Sender or message did not match."));
                continue;
            }
            var binding = Resolve(state, mail, identity);
            if (binding is null)
            {
                if (prior is null)
                    state = Quarantine(state, mail, new QuarantineBinding(identity, "No unique conversation thread matched this reply."));
                continue;
            }
            if (!mail.Authenticated)
            {
                state = Quarantine(state, mail, new QuarantineBinding(identity,
                    "Matched thread; sender authentication is unavailable. Review and accept this individual reply only.", binding.Value.Conversation.Id));
                continue;
            }
            if (prior is not null)
                state = state with { Quarantine = state.Quarantine.Where(item => item != prior).ToArray() };
            state = Attach(state, mail, new IncomingBinding(identity, binding.Value, DotMessageTrust.Authenticated));
        }
        return state;
    }

    internal static DotWorkspaceState Accept(DotWorkspaceState state, DotAcceptReplyRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var identity = DotWorkspaceRules.Identity(state.Settings);
        if (identity != request.MailboxIdentity)
            throw new InvalidOperationException("The mailbox connection has changed.");
        var entry = state.Quarantine.SingleOrDefault(item => item.MessageId == request.MessageId && item.MailboxIdentity == identity);
        if (entry is not { CanAccept: true, Candidate: { } mail } || !DotWorkspaceRules.ValidIncoming(mail) ||
            !DotWorkspaceRules.SameAddress(mail.From, state.Settings.Recipient))
            throw new InvalidOperationException("This reply cannot be accepted.");
        var binding = Resolve(state, mail, identity);
        if (binding is null || binding.Value.Conversation.Id != entry.ConversationId)
            throw new InvalidOperationException("The reply no longer matches the original conversation.");
        var remaining = state.Quarantine.Where(item => item != entry).ToArray();
        var cleared = state with { Quarantine = remaining };
        return Attach(cleared, mail, new IncomingBinding(identity, binding.Value, DotMessageTrust.UserAccepted));
    }

    private static DotWorkspaceState Attach(DotWorkspaceState state, DotIncomingMail mail, IncomingBinding binding)
    {
        var (conversation, parent) = binding.Thread;
        var message = new DotMessage
        {
            Id = Guid.NewGuid(), RequestId = parent.RequestId, MessageId = mail.MessageId, MailboxIdentity = binding.Identity,
            Role = DotMessageRole.Dot, Trust = binding.Trust, Text = mail.Body, At = mail.ReceivedAt, Subject = mail.Subject,
            InReplyTo = mail.InReplyTo, References = mail.References.ToArray(), Attachments = DotWorkspaceRules.CopyAttachments(mail.Attachments)
        };
        state = DotWorkspaceService.Append(state, conversation.Id, message);
        var report = DotReportParser.Parse(mail.Body, parent.RequestId);
        return DotWorkspaceService.ReplaceConversation(state, conversation.Id, current =>
        {
            var history = current.Messages.Select(item => item.Role == DotMessageRole.User && item.RequestId == parent.RequestId &&
                item.Delivery is DotDeliveryStatus.Sending or DotDeliveryStatus.Uncertain ? item with
                {
                    Delivery = DotDeliveryStatus.Accepted,
                    DeliveryDetail = binding.Trust == DotMessageTrust.Authenticated ? "Authenticated reply received." : "Reply manually accepted by you."
                } : item).ToArray();
            var updated = current with { Messages = history };
            var latest = history.LastOrDefault(item => item.Role == DotMessageRole.User && item.MailboxIdentity == binding.Identity);
            if (report is null || latest?.RequestId != report.RequestId || current.LatestReport?.RequestId == report.RequestId && current.ReportAt > mail.ReceivedAt)
                return updated;
            return updated with { LatestReport = report, ReportAt = mail.ReceivedAt, ReportTrust = binding.Trust };
        });
    }

    private static (DotConversation Conversation, DotMessage Parent)? Resolve(DotWorkspaceState state, DotIncomingMail mail, string identity)
    {
        var known = new Dictionary<string, (DotConversation, DotMessage)>(StringComparer.Ordinal);
        for (var i = 0; i < state.Conversations.Count; i++)
        {
            var conversation = state.Conversations[i];
            for (var j = 0; j < conversation.Messages.Count; j++)
            {
                var message = conversation.Messages[j];
                if (message.MailboxIdentity == identity && (message.Role == DotMessageRole.Dot || message.Delivery != DotDeliveryStatus.Rejected))
                    known.TryAdd(message.MessageId, (conversation, message));
            }
        }
        (DotConversation, DotMessage)? found = null;
        for (var i = 0; i < mail.References.Count; i++)
        {
            if (!known.TryGetValue(mail.References[i], out var candidate))
                continue;
            if (found is { } current && current.Item1.Id != candidate.Item1.Id)
                return null;
            found = candidate;
        }
        if (mail.InReplyTo is { } reply && known.TryGetValue(reply, out var direct))
        {
            if (found is { } current && current.Item1.Id != direct.Item1.Id)
                return null;
            found = direct;
        }
        return found;
    }

    private static bool Admitted(DotWorkspaceState state, string identity, string messageId) => state.Conversations.Any(conversation =>
        conversation.Messages.Any(message => message.MailboxIdentity == identity && message.MessageId == messageId));

    private static DotWorkspaceState Quarantine(DotWorkspaceState state, DotIncomingMail mail, QuarantineBinding binding)
    {
        var canAccept = binding.ConversationId is not null;
        if (state.Quarantine.Count >= DotWorkspaceRules.MaximumQuarantine)
        {
            var oldestDiscardable = state.Quarantine.FirstOrDefault(item => !item.CanAccept);
            if (oldestDiscardable is null)
            {
                if (!canAccept)
                    return state;
                throw new InvalidDataException("The Dot review queue is full; mailbox cursor was not advanced.");
            }
            state = state with { Quarantine = state.Quarantine.Where(item => item != oldestDiscardable).ToArray() };
        }
        var candidate = canAccept ? mail with { Attachments = DotWorkspaceRules.CopyAttachments(mail.Attachments), References = mail.References.ToArray() } : null;
        var entry = new DotQuarantinedMail
        {
            MessageId = mail.MessageId, MailboxIdentity = binding.Identity, From = DotWorkspaceRules.Text(mail.From, 320) ? mail.From : "",
            At = mail.ReceivedAt, Reason = binding.Reason, ConversationId = binding.ConversationId, CanAccept = canAccept,
            Text = candidate?.Body ?? "", Subject = candidate?.Subject ?? "", Candidate = candidate
        };
        return state with { Quarantine = [.. state.Quarantine, entry] };
    }

    private readonly record struct IncomingBinding(string Identity, (DotConversation Conversation, DotMessage Parent) Thread, DotMessageTrust Trust);
    private readonly record struct QuarantineBinding(string Identity, string Reason, Guid? ConversationId = null);
}
