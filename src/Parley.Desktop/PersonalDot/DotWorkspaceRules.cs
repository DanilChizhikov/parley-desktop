using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;

namespace Parley.Desktop.PersonalDot;

internal static class DotWorkspaceRules
{
    internal const int MaximumConversations = 256;
    internal const int MaximumMessages = 4096;
    internal const int MaximumQuarantine = 1024;
    internal const int MaximumAttachments = 8;
    internal const int MaximumAttachmentBytes = 4 * 1024 * 1024;
    internal const int MaximumText = 128 * 1024;
    internal const int MaximumContext = 256 * 1024;
    internal const int MaximumReferences = 64;
    internal const int MaximumPollMessages = 100;
    private const long MaximumStoredText = 8L * 1024 * 1024;
    private const long MaximumStoredAttachments = 20L * 1024 * 1024;

    internal static string Identity(DotConnectionSettings settings)
    {
        if (!string.IsNullOrEmpty(settings.RelayEndpoint)) return settings.CredentialReference;
        var input = string.Join('\n', settings.Sender.ToLowerInvariant(), settings.Recipient.ToLowerInvariant(),
            settings.UserName.ToLowerInvariant(), settings.SmtpHost.ToLowerInvariant(), settings.SmtpPort.ToString(System.Globalization.CultureInfo.InvariantCulture),
            settings.ImapHost.ToLowerInvariant(), settings.ImapPort.ToString(System.Globalization.CultureInfo.InvariantCulture), settings.CredentialReference);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
    }

    internal static string DraftIdentity(DotWorkspaceState state) => !string.IsNullOrEmpty(state.Settings.RelayEndpoint) ? state.ConnectionRevision.ToString("N") : $"{Identity(state.Settings)}:{state.ConnectionRevision:N}";

    internal static void RequireSettings(DotConnectionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!Address(settings.Sender) || !Address(settings.Recipient) || SameAddress(settings.Sender, settings.Recipient) ||
            !Address(settings.UserName) || !SameAddress(settings.Sender, settings.UserName) ||
            !Host(settings.SmtpHost) || !Host(settings.ImapHost) || settings.SmtpPort is not (465 or 587) || settings.ImapPort is not (993 or 143) ||
            !Text(settings.CredentialReference, 256) || string.IsNullOrWhiteSpace(settings.CredentialReference))
            throw new InvalidOperationException("Configure your authorized mailbox and Dot address first.");
    }

    internal static void RequireReady(DotWorkspaceState state)
    {
        if (!state.Settings.Enabled || !state.ConnectionVerified)
            throw new InvalidOperationException("Connect and verify your Dot mailbox first.");
        RequireSettings(state.Settings);
    }

    internal static void RequireSend(DotSendRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ConversationId == Guid.Empty || request.RequestId == Guid.Empty || string.IsNullOrEmpty(request.ExpectedSettingsIdentity) || !Text(request.ExpectedSettingsIdentity, 128) || !Text(request.Text, MaximumText) || !Text(request.ContextText, MaximumContext) ||
            !Text(request.ContextLabel, 256) || !Attachments(request.Attachments) ||
            string.IsNullOrWhiteSpace(request.Text) && request.Attachments.Count == 0)
            throw new InvalidOperationException("The Dot request is empty or exceeds the allowed size.");
    }

    internal static bool ValidIncoming(DotIncomingMail mail) => ValidMessageId(mail.MessageId) && Address(mail.From) &&
        Text(mail.Subject, 998) && Text(mail.Body, MaximumText) && References(mail.References) &&
        (mail.InReplyTo is null || ValidMessageId(mail.InReplyTo)) && Attachments(mail.Attachments);

    internal static bool SameAddress(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    internal static bool ValidMessageId(string? id) => id is { Length: > 4 and <= 998 } && id[0] == '<' && id[^1] == '>' &&
        id.AsSpan(1, id.Length - 2).IndexOf('@') >= 0 && !id.AsSpan(1, id.Length - 2).ContainsAny('<', '>') &&
        !id.Any(char.IsWhiteSpace) && !id.Any(char.IsControl);

    internal static bool Text(string? text, int maximum) => text is not null && text.Length <= maximum && !text.Contains('\0');

    internal static bool Attachments(IReadOnlyList<DotAttachment>? attachments)
    {
        if (attachments is null || attachments.Count > MaximumAttachments)
            return false;
        long bytes = 0;
        for (var i = 0; i < attachments.Count; i++)
        {
            var attachment = attachments[i];
            if (attachment is null || !Text(attachment.Name, 255) || string.IsNullOrWhiteSpace(attachment.Name) ||
                attachment.Name is "." or ".." || attachment.Name.IndexOfAny(['/', '\\', ':']) >= 0 || attachment.Name.Any(char.IsControl) ||
                !Text(attachment.ContentType, 127) || !attachment.ContentType.Contains('/') || attachment.ContentType.Any(char.IsControl) ||
                attachment.Bytes is null || attachment.Bytes.Length > MaximumAttachmentBytes)
                return false;
            bytes += attachment.Bytes.Length;
            if (bytes > MaximumAttachmentBytes)
                return false;
        }
        return true;
    }

    internal static IReadOnlyList<DotAttachment> CopyAttachments(IReadOnlyList<DotAttachment> attachments) =>
        attachments.Select(item => item with { Bytes = item.Bytes.ToArray() }).ToArray();

    internal static void RequireState(DotWorkspaceState state)
    {
        if (state.Version != 1 || state.Settings is null || state.Conversations is null || state.Quarantine is null ||
            state.Conversations.Count > MaximumConversations || state.Quarantine.Count > MaximumQuarantine ||
            state.Cursor is { Length: > 2048 })
            throw new InvalidDataException("The Dot workspace has an invalid structure.");
        var totalMessages = 0;
        long totalText = 0, totalAttachments = 0;
        var ids = new HashSet<Guid>();
        var messageIds = new HashSet<Guid>();
        var mailIds = new HashSet<(string, string)>();
        for (var i = 0; i < state.Conversations.Count; i++)
        {
            var conversation = state.Conversations[i];
            if (conversation is null || conversation.Id == Guid.Empty || !ids.Add(conversation.Id) || !Text(conversation.Title, 256) || conversation.Messages is null)
                throw new InvalidDataException("The Dot conversation is invalid.");
            totalMessages += conversation.Messages.Count;
            if (totalMessages > MaximumMessages)
                throw new InvalidDataException("The Dot workspace message limit was reached.");
            for (var j = 0; j < conversation.Messages.Count; j++)
            {
                var message = conversation.Messages[j];
                if (message is null || message.Id == Guid.Empty || !messageIds.Add(message.Id) || message.RequestId == Guid.Empty ||
                    !ValidMessageId(message.MessageId) || !Text(message.MailboxIdentity, 128) || !mailIds.Add((message.MailboxIdentity, message.MessageId)) ||
                    !Text(message.Text, MaximumText) || !Text(message.ContextText, MaximumContext) || !Text(message.Subject, 998) ||
                    !Text(message.ContextLabel, 256) || !References(message.References) || !Attachments(message.Attachments))
                    throw new InvalidDataException("The Dot workspace message is invalid.");
                totalText += message.Text.Length + (long)message.ContextText.Length + message.Subject.Length + message.References.Sum(id => id.Length);
                totalAttachments += message.Attachments.Sum(item => (long)item.Bytes.Length);
                if (totalText > MaximumStoredText || totalAttachments > MaximumStoredAttachments)
                    throw new InvalidDataException("The Dot workspace storage limit was reached.");
            }
        }
        for (var i = 0; i < state.Quarantine.Count; i++)
        {
            var entry = state.Quarantine[i];
            if (entry is null || !ValidMessageId(entry.MessageId) || !Text(entry.MailboxIdentity, 128) ||
                !mailIds.Add((entry.MailboxIdentity, entry.MessageId)) || !Text(entry.Text, MaximumText) || !Text(entry.Subject, 998) ||
                entry.CanAccept != (entry.Candidate is not null) || entry.CanAccept && (entry.ConversationId is null ||
                !ValidIncoming(entry.Candidate!) || entry.Candidate!.MessageId != entry.MessageId || entry.Candidate.Body != entry.Text || entry.Candidate.Subject != entry.Subject))
                throw new InvalidDataException("The Dot quarantine contains an invalid reply.");
            totalText += entry.Text.Length + (long)entry.Subject.Length + (entry.Candidate?.Body.Length ?? 0);
            totalAttachments += entry.Candidate?.Attachments.Sum(item => (long)item.Bytes.Length) ?? 0;
            if (totalText > MaximumStoredText || totalAttachments > MaximumStoredAttachments)
                throw new InvalidDataException("The Dot workspace storage limit was reached.");
        }
    }

    private static bool References(IReadOnlyList<string>? references) => references is { Count: <= MaximumReferences } && references.All(ValidMessageId);
    private static bool Address(string? value) => value is { Length: > 2 and <= 320 } && !value.Any(char.IsControl) &&
        MailAddress.TryCreate(value, out var parsed) && parsed.DisplayName.Length == 0 && parsed.Address == value;
    private static bool Host(string? value) => value is { Length: > 0 and <= 253 } && Uri.CheckHostName(value) != UriHostNameType.Unknown;
}
