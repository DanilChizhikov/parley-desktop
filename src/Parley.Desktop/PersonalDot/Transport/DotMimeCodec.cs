using MimeKit;

namespace Parley.Desktop.PersonalDot.Transport;

internal static class DotMimeCodec
{
    internal const int MaximumMessageBytes = 8 * 1024 * 1024;
    internal const int MaximumAttachmentBytes = 4 * 1024 * 1024;
    internal const int MaximumAttachments = 8;
    internal const int MaximumBodyLength = 128 * 1024;

    internal static MimeMessage Create(DotOutgoingMail mail)
    {
        if (!DotMailIdentity.TryMailbox(mail.Settings.Sender, out var sender) ||
            !DotMailIdentity.TryMailbox(mail.Settings.Recipient, out var recipient) ||
            DotMailIdentity.MessageId(mail.MessageId) != mail.MessageId || !IsHeader(mail.Subject, 512) ||
            mail.Body.Length > 4 * MaximumBodyLength || mail.Attachments.Count > MaximumAttachments ||
            mail.References.Count > 64)
        {
            throw new ArgumentException("The message exceeds the mail transport bounds or has an invalid header.");
        }

        var message = new MimeMessage();
        try
        {
            message.From.Add(sender);
            message.To.Add(recipient);
            message.MessageId = mail.MessageId[1..^1];
            message.Subject = mail.Subject;
            if (mail.InReplyTo is not null)
            {
                message.InReplyTo = RequiredId(mail.InReplyTo);
            }

            for (var index = 0; index < mail.References.Count; index++)
            {
                message.References.Add(RequiredId(mail.References[index]));
            }

            var builder = new BodyBuilder { TextBody = mail.Body };
            long total = 0;
            for (var index = 0; index < mail.Attachments.Count; index++)
            {
                var attachment = mail.Attachments[index];
                total += attachment.Bytes.Length;
                if (attachment.Bytes.Length > MaximumAttachmentBytes || total > MaximumAttachmentBytes ||
                    !IsHeader(attachment.Name, 255) || !IsSafeName(attachment.Name) ||
                    !ContentType.TryParse(attachment.ContentType, out var contentType))
                {
                    throw new ArgumentException("An attachment is invalid or exceeds the mail transport bounds.");
                }

                builder.Attachments.Add(attachment.Name, attachment.Bytes, contentType);
            }

            message.Body = builder.ToMessageBody();
            return message;
        }
        catch
        {
            message.Dispose();
            throw;
        }
    }

    internal static DotIncomingMail? Read(MimeMessage message, DateTimeOffset receivedAt, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var senders = message.From.Mailboxes.Take(2).ToArray();
        if (senders.Length != 1 || !DotMailIdentity.TryMailbox(senders[0].Address, out _) ||
            message.Headers.Count(header => header.Id == HeaderId.From) != 1 ||
            !TryReadHeaderIds(message, HeaderId.MessageId, out var messageIds) || messageIds.Length != 1 ||
            !TryReadHeaderIds(message, HeaderId.InReplyTo, out var replies) || replies.Length > 1 ||
            !TryReadHeaderIds(message, HeaderId.References, out var references))
        {
            return null;
        }

        var body = message.TextBody;
        var subject = message.Subject ?? string.Empty;
        if (body is null || body.Length > MaximumBodyLength || body.Contains('\0') || !IsHeader(subject, 998))
        {
            return null;
        }

        var attachments = new List<DotAttachment>();
        long total = 0;
        foreach (var entity in message.Attachments)
        {
            token.ThrowIfCancellationRequested();
            if (attachments.Count == MaximumAttachments || entity is not MimePart part || part.Content is null)
            {
                return null;
            }

            var name = part.FileName;
            var type = part.ContentType.MimeType;
            if (string.IsNullOrEmpty(name) || !IsHeader(name, 255) || !IsSafeName(name) || !IsHeader(type, 127))
            {
                return null;
            }

            using var content = new MemoryStream();
            part.Content.DecodeTo(content, token);
            total += content.Length;
            if (total > MaximumAttachmentBytes)
            {
                return null;
            }

            attachments.Add(new DotAttachment { Name = name, ContentType = type, Bytes = content.ToArray() });
        }

        return new DotIncomingMail
        {
            MessageId = messageIds[0],
            From = senders[0].Address,
            InReplyTo = replies.SingleOrDefault(),
            References = references,
            Subject = subject,
            Body = body,
            ReceivedAt = receivedAt,
            Authenticated = false,
            Attachments = attachments
        };
    }

    private static bool TryReadHeaderIds(MimeMessage message, HeaderId headerId, out string[] ids)
    {
        ids = [];
        var headers = message.Headers.Where(header => header.Id == headerId).Take(2).ToArray();
        if (headers.Length == 0)
        {
            return true;
        }

        if (headers.Length != 1)
        {
            return false;
        }

        var value = headers[0].Value;
        if (value.Length > 64 * 999)
        {
            return false;
        }

        var parts = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is 0 or > 64)
        {
            return false;
        }

        for (var index = 0; index < parts.Length; index++)
        {
            if (DotMailIdentity.MessageId(parts[index]) != parts[index])
            {
                return false;
            }
        }

        ids = parts;
        return true;
    }

    private static string RequiredId(string value)
    {
        var id = DotMailIdentity.MessageId(value);
        if (id is null)
        {
            throw new ArgumentException("Invalid message reference.");
        }

        return id[1..^1];
    }

    private static bool IsHeader(string value, int limit) => value.Length <= limit && !value.Any(char.IsControl);

    private static bool IsSafeName(string value) => value.Length > 0 && value is not "." and not ".." &&
        !value.Contains('/') && !value.Contains('\\') && !value.Contains(':');

}
