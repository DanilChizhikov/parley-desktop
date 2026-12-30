using System.Security.Cryptography;
using System.Text;
using MailKit.Security;
using MimeKit;

namespace Parley.Desktop.PersonalDot.Transport;

internal static class DotMailIdentity
{
    internal static string CredentialReference(DotConnectionSettings settings)
    {
        var value = $"{settings.Sender.Trim()}\n{UserName(settings)}\n{settings.SmtpHost.Trim().ToLowerInvariant()}\n{settings.SmtpPort}\n{settings.ImapHost.Trim().ToLowerInvariant()}\n{settings.ImapPort}";
        var bytes = Encoding.UTF8.GetBytes(value);
        var digest = SHA256.HashData(bytes);
        return "personal-dot/" + Convert.ToHexString(digest);
    }

    internal static string UserName(DotConnectionSettings settings) =>
        string.IsNullOrWhiteSpace(settings.UserName) ? settings.Sender.Trim() : settings.UserName.Trim();

    internal static bool IsValid(DotConnectionSettings settings)
    {
        return TryMailbox(settings.Sender, out var sender) && TryMailbox(settings.Recipient, out var recipient) &&
               !string.Equals(sender.Address, recipient.Address, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(UserName(settings), sender.Address, StringComparison.OrdinalIgnoreCase) &&
               IsHost(settings.SmtpHost) && IsHost(settings.ImapHost) &&
               settings.SmtpPort is 465 or 587 && settings.ImapPort is 993 or 143 &&
               string.Equals(settings.CredentialReference, CredentialReference(settings), StringComparison.Ordinal);
    }

    internal static bool TryMailbox(string? value, out MailboxAddress mailbox)
    {
        mailbox = null!;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 320 || value.Any(char.IsControl) ||
            !MailboxAddress.TryParse(value, out var parsed) || !string.Equals(parsed.Address, value.Trim(), StringComparison.Ordinal) ||
            !parsed.Address.Contains('@'))
        {
            return false;
        }

        mailbox = parsed;
        return true;
    }

    internal static SecureSocketOptions SmtpSecurity(int port) => port switch
    {
        465 => SecureSocketOptions.SslOnConnect,
        587 => SecureSocketOptions.StartTls,
        _ => throw new ArgumentException("SMTP requires an explicit TLS port.")
    };

    internal static SecureSocketOptions ImapSecurity(int port) => port switch
    {
        993 => SecureSocketOptions.SslOnConnect,
        143 => SecureSocketOptions.StartTls,
        _ => throw new ArgumentException("IMAP requires an explicit TLS port.")
    };

    internal static string? MessageId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 998)
        {
            return null;
        }

        var id = value.Trim();
        if (id.StartsWith('<') && id.EndsWith('>'))
        {
            id = id[1..^1];
        }

        if (id.Length == 0 || id.Any(character => character <= ' ' || character >= 127 || character is '<' or '>') ||
            !id.Contains('@'))
        {
            return null;
        }

        return "<" + id + ">";
    }

    private static bool IsHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Length > 253 || host.Any(char.IsControl))
        {
            return false;
        }

        var name = host.Trim();
        return Uri.CheckHostName(name) is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6;
    }
}
