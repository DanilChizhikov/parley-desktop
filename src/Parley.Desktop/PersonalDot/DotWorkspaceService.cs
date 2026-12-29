namespace Parley.Desktop.PersonalDot;

internal sealed class DotWorkspaceService(DotWorkspaceStore store, IDotMailTransport transport)
{
    private readonly SemaphoreSlim _operations = new(1, 1);

    internal Task<DotWorkspaceState> ReadAsync(CancellationToken token) => store.ReadAsync(token);

    internal async Task<DotConversation> CreateConversationAsync(string title, CancellationToken token)
    {
        if (!DotWorkspaceRules.Text(title, 256) || string.IsNullOrWhiteSpace(title))
            throw new InvalidOperationException("Enter a conversation title.");
        var created = new DotConversation { Id = Guid.NewGuid(), Title = title.Trim(), UpdatedAt = DateTimeOffset.UtcNow };
        await store.UpdateAsync(state => state with { Conversations = [created, .. state.Conversations] }, token).ConfigureAwait(false);
        return created;
    }

    internal Task<DotWorkspaceState> RenameConversationAsync(DotRenameRequest request, CancellationToken token)
    {
        if (!DotWorkspaceRules.Text(request.Title, 256) || string.IsNullOrWhiteSpace(request.Title))
            throw new InvalidOperationException("Enter a conversation title.");
        return store.UpdateAsync(state => ReplaceConversation(state, request.ConversationId,
            conversation => conversation with { Title = request.Title.Trim() }), token);
    }

    internal Task<DotWorkspaceState> SaveSettingsAsync(DotConnectionSettings settings, CancellationToken token) =>
        SaveSettingsAsync(settings, null, token);

    internal async Task<DotWorkspaceState> SaveSettingsAsync(DotConnectionSettings settings, Func<CancellationToken, Task>? saveCredential, CancellationToken token)
    {
        if (settings.Enabled)
            DotWorkspaceRules.RequireSettings(settings);
        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var lease = await store.AcquireOperationAsync(token).ConfigureAwait(false);
            await store.UpdateAsync(state => state with { ConnectionVerified = false, ConnectionRevision = Guid.NewGuid() }, token).ConfigureAwait(false);
            if (saveCredential is not null)
                await saveCredential(token).ConfigureAwait(false);
            return await store.UpdateAsync(state => state with
            {
                Settings = settings,
                ConnectionVerified = false,
                Cursor = state.Settings == settings ? state.Cursor : null,
                PollError = null
            }, token).ConfigureAwait(false);
        }
        finally { _operations.Release(); }
    }

    internal async Task<DotWorkspaceState> DisconnectAsync(CancellationToken token)
    {
        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var lease = await store.AcquireOperationAsync(token).ConfigureAwait(false);
            return await store.UpdateAsync(state => state with
            {
                Settings = state.Settings with { Enabled = false }, ConnectionVerified = false,
                ConnectionRevision = Guid.NewGuid(), Cursor = null, PollError = null
            }, token).ConfigureAwait(false);
        }
        finally { _operations.Release(); }
    }

    internal Task<DotConnectionResult> TestConnectionAsync(CancellationToken token) =>
        TestConnectionAsync(null, token);

    internal async Task<DotConnectionResult> TestConnectionAsync(string? expectedDraftIdentity, CancellationToken token)
    {
        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var lease = await store.AcquireOperationAsync(token).ConfigureAwait(false);
            var state = await store.ReadAsync(token).ConfigureAwait(false);
            if (expectedDraftIdentity is not null && expectedDraftIdentity != DotWorkspaceRules.DraftIdentity(state))
                return new DotConnectionResult(false, "Connection settings changed.");
            var settings = state.Settings;
            DotWorkspaceRules.RequireSettings(settings);
            var identity = DotWorkspaceRules.DraftIdentity(state);
            var revoked = await store.UpdateAsync(current => DotWorkspaceRules.DraftIdentity(current) == identity
                ? current with { ConnectionVerified = false } : current, token).ConfigureAwait(false);
            if (DotWorkspaceRules.DraftIdentity(revoked) != identity)
                return new DotConnectionResult(false, "Connection settings changed.");
            var result = await transport.TestAsync(settings, token).ConfigureAwait(false);
            var updated = await store.UpdateAsync(current => DotWorkspaceRules.DraftIdentity(current) == identity ? current with
            {
                ConnectionVerified = result.Connected && settings.Enabled
            } : current, token).ConfigureAwait(false);
            return DotWorkspaceRules.DraftIdentity(updated) == identity ? result : new DotConnectionResult(false, "Connection settings changed.");
        }
        finally { _operations.Release(); }
    }

    internal async Task<DotWorkspaceState> SendAsync(DotSendRequest request, CancellationToken token)
    {
        DotWorkspaceRules.RequireSend(request);
        var attachments = DotWorkspaceRules.CopyAttachments(request.Attachments);
        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var lease = await store.AcquireOperationAsync(token).ConfigureAwait(false);
            var requestId = request.RequestId;
            DotOutgoingMail? outgoing = null;
            await store.UpdateAsync(state =>
            {
                DotWorkspaceRules.RequireReady(state);
                if (request.ExpectedSettingsIdentity != DotWorkspaceRules.DraftIdentity(state))
                    throw new InvalidOperationException("The mailbox changed after this draft was prepared. Review the draft again before sending.");
                if (state.Conversations.Any(item => item.Messages.Any(message => message.Id == requestId || message.RequestId == requestId)))
                    throw new InvalidOperationException("This exact Dot request is already in the workspace. It was not resent.");
                var conversation = FindConversation(state, request.ConversationId);
                var identity = DotWorkspaceRules.Identity(state.Settings);
                var latestRequest = conversation.Messages.LastOrDefault(message => message.MailboxIdentity == identity &&
                    message.Role == DotMessageRole.User && message.Delivery == DotDeliveryStatus.Accepted && !message.UncertaintyAbandoned);
                var previous = latestRequest is null ? null : conversation.Messages.LastOrDefault(message =>
                    message.MailboxIdentity == identity && message.Role == DotMessageRole.Dot && message.RequestId == latestRequest.RequestId) ?? latestRequest;
                if (conversation.Messages.Any(message => message.MailboxIdentity == identity && message.Role == DotMessageRole.User &&
                    !message.UncertaintyAbandoned && message.Delivery is DotDeliveryStatus.Sending or DotDeliveryStatus.Uncertain))
                    throw new InvalidOperationException("Check the original uncertain delivery before sending another request in this conversation.");
                var messageId = $"<{requestId:N}@parley.local>";
                var subject = latestRequest?.Subject ?? $"[Parley Dot {conversation.Id:N}] {SafeSubject(conversation.Title)}";
                var references = previous is null ? Array.Empty<string>() : previous.References.Append(previous.MessageId).Distinct(StringComparer.Ordinal)
                    .TakeLast(DotWorkspaceRules.MaximumReferences).ToArray();
                var message = new DotMessage
                {
                    Id = requestId, RequestId = requestId, MessageId = messageId, Role = DotMessageRole.User,
                    MailboxIdentity = identity, Text = request.Text, ContextLabel = request.ContextLabel,
                    ContextText = request.ContextText, Attachments = attachments, At = DateTimeOffset.UtcNow,
                    Delivery = DotDeliveryStatus.Sending, Subject = subject, InReplyTo = previous?.MessageId, References = references
                };
                outgoing = new DotOutgoingMail
                {
                    Settings = state.Settings, ConversationId = conversation.Id, RequestId = requestId,
                    MessageId = messageId, InReplyTo = message.InReplyTo, References = references,
                    Subject = subject, Body = ComposeBody(message), Attachments = attachments
                };
                return Append(state, conversation.Id, message);
            }, token).ConfigureAwait(false);
            var mail = outgoing ?? throw new InvalidOperationException("The outgoing Dot request was not saved.");
            DotSendResult result;
            try
            {
                var current = await store.ReadAsync(token).ConfigureAwait(false);
                if (current.Settings != mail.Settings || !current.ConnectionVerified)
                    result = new DotSendResult(DotDeliveryStatus.Rejected, "Connection changed before sending.");
                else
                {
                    token.ThrowIfCancellationRequested();
                    result = await transport.SendAsync(mail, token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                await SetDeliveryAsync(requestId, new DotSendResult(DotDeliveryStatus.Uncertain, "Delivery interrupted; check before retrying.")).ConfigureAwait(false);
                throw;
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                result = new DotSendResult(DotDeliveryStatus.Uncertain, "Could not confirm delivery; check the original message.");
            }
            return await SetDeliveryAsync(requestId, result).ConfigureAwait(false);
        }
        finally { _operations.Release(); }
    }

    internal async Task<DotWorkspaceState> ReconcileAsync(Guid requestId, CancellationToken token)
    {
        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var lease = await store.AcquireOperationAsync(token).ConfigureAwait(false);
            var state = await store.ReadAsync(token).ConfigureAwait(false);
            DotWorkspaceRules.RequireReady(state);
            var message = state.Conversations.SelectMany(conversation => conversation.Messages).SingleOrDefault(item =>
                item.Role == DotMessageRole.User && item.RequestId == requestId);
            if (message is null || message.MailboxIdentity != DotWorkspaceRules.Identity(state.Settings) ||
                message.Delivery is not (DotDeliveryStatus.Uncertain or DotDeliveryStatus.Sending))
                return state;
            var request = new DotReconcileRequest(state.Settings, message.MessageId);
            var result = await transport.ReconcileAsync(request, token).ConfigureAwait(false);
            return await SetDeliveryAsync(requestId, result.Status == DotDeliveryStatus.Accepted ? result :
                new DotSendResult(DotDeliveryStatus.Uncertain, "Delivery remains uncertain; no message was resent.")).ConfigureAwait(false);
        }
        finally { _operations.Release(); }
    }

    internal async Task<DotWorkspaceState> PollAsync(CancellationToken token)
    {
        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var lease = await store.AcquireOperationAsync(token).ConfigureAwait(false);
            var state = await store.ReadAsync(token).ConfigureAwait(false);
            if (!state.Settings.Enabled || !state.ConnectionVerified)
                return state;
            DotWorkspaceRules.RequireReady(state);
            var request = new DotPollRequest(state.Settings, state.Cursor);
            var result = await transport.PollAsync(request, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (result.Messages is null || result.Messages.Count > DotWorkspaceRules.MaximumPollMessages || result.Cursor is { Length: > 2048 })
                throw new InvalidDataException("The Dot mailbox page exceeded its bounds.");
            return await store.UpdateAsync(current =>
            {
                if (current.Settings != state.Settings || !current.ConnectionVerified || current.Cursor != state.Cursor)
                    return current;
                var next = DotIncomingAdmission.Apply(current, result.Messages, token);
                return next with { Cursor = result.Cursor ?? current.Cursor, PollError = result.Error is null ? null : "Some mailbox items could not be retrieved." };
            }, token).ConfigureAwait(false);
        }
        finally { _operations.Release(); }
    }

    internal async Task<DotWorkspaceState> AcceptReplyAsync(DotAcceptReplyRequest request, CancellationToken token)
    {
        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var lease = await store.AcquireOperationAsync(token).ConfigureAwait(false);
            return await store.UpdateAsync(state => DotIncomingAdmission.Accept(state, request, token), token).ConfigureAwait(false);
        }
        finally { _operations.Release(); }
    }

    internal async Task<DotWorkspaceState> AbandonUncertainAsync(Guid requestId, CancellationToken token)
    {
        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var lease = await store.AcquireOperationAsync(token).ConfigureAwait(false);
            return await store.UpdateAsync(state =>
            {
                var identity = DotWorkspaceRules.Identity(state.Settings);
                var conversation = state.Conversations.SingleOrDefault(item => item.Messages.Any(message =>
                    message.Role == DotMessageRole.User && message.RequestId == requestId && message.MailboxIdentity == identity));
                if (conversation is null)
                    throw new InvalidOperationException("The original request does not belong to the current mailbox.");
                return ReplaceConversation(state, conversation.Id, item => item with
                {
                    Messages = item.Messages.Select(message => message.Role == DotMessageRole.User && message.RequestId == requestId &&
                        message.Delivery is DotDeliveryStatus.Uncertain or DotDeliveryStatus.Sending ? message with
                        {
                            Delivery = DotDeliveryStatus.Uncertain, UncertaintyAbandoned = true,
                            DeliveryDetail = "You set aside the unresolved delivery. No message was resent or cancelled."
                        } : message).ToArray()
                });
            }, token).ConfigureAwait(false);
        }
        finally { _operations.Release(); }
    }

    private Task<DotWorkspaceState> SetDeliveryAsync(Guid requestId, DotSendResult result) => store.UpdateAsync(state =>
    {
        var conversation = state.Conversations.SingleOrDefault(item => item.Messages.Any(message => message.Role == DotMessageRole.User && message.RequestId == requestId));
        if (conversation is null)
            return state;
        var status = result.Status is DotDeliveryStatus.Accepted or DotDeliveryStatus.Rejected ? result.Status : DotDeliveryStatus.Uncertain;
        var messages = conversation.Messages.Select(message => message.Role == DotMessageRole.User && message.RequestId == requestId &&
            message.Delivery is DotDeliveryStatus.Sending or DotDeliveryStatus.Uncertain ? message with
            {
                Delivery = status,
                DeliveryDetail = status switch
                {
                    DotDeliveryStatus.Accepted => "Accepted by the sending mailbox; awaiting Dot reply.",
                    DotDeliveryStatus.Rejected => "The sending mailbox did not accept the request.",
                    _ => "Delivery is uncertain. Check the original request before retrying."
                }
            } : message).ToArray();
        return ReplaceConversation(state, conversation.Id, item => item with { Messages = messages });
    }, CancellationToken.None);

    internal static DotWorkspaceState Append(DotWorkspaceState state, Guid conversationId, DotMessage message) =>
        ReplaceConversation(state, conversationId, conversation => conversation with
        {
            Messages = [.. conversation.Messages, message],
            UpdatedAt = message.At > conversation.UpdatedAt ? message.At : conversation.UpdatedAt,
            LatestReport = message.Role == DotMessageRole.User ? null : conversation.LatestReport,
            ReportAt = message.Role == DotMessageRole.User ? null : conversation.ReportAt,
            ReportTrust = message.Role == DotMessageRole.User ? null : conversation.ReportTrust
        });

    internal static DotWorkspaceState ReplaceConversation(DotWorkspaceState state, Guid id, Func<DotConversation, DotConversation> replace)
    {
        var found = false;
        var conversations = state.Conversations.Select(item =>
        {
            if (item.Id != id)
                return item;
            found = true;
            return replace(item);
        }).ToArray();
        if (!found)
            throw new InvalidOperationException("The Dot conversation no longer exists.");
        return state with { Conversations = conversations };
    }

    private static DotConversation FindConversation(DotWorkspaceState state, Guid id) => state.Conversations.SingleOrDefault(item => item.Id == id)
        ?? throw new InvalidOperationException("The Dot conversation no longer exists.");

    private static string SafeSubject(string title) => new(title.Where(character => !char.IsControl(character)).Take(180).ToArray());

    private static string ComposeBody(DotMessage message) => $"{message.Text}\n\n" +
        (string.IsNullOrWhiteSpace(message.ContextText) ? "" : $"Selected context ({message.ContextLabel}):\n{message.ContextText}\n\n") +
        $"Parley request ID: {message.RequestId:D}. Please reply to this email thread. If reporting progress or asking a decision, " +
        "you may optionally include a fenced parley-dot-report JSON block with version:1, requestId matching the ID above, " +
        "status: ack/working/question/completed/blocked, summary, optional question, tasks (taskId,title,agent,optional model,state,dependsOn,optional notes). " +
        "Report actual known information only. Plain-text replies are welcome; do not invent metrics or subagents.";
}
