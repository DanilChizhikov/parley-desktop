using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace Parley.Desktop.PersonalDot.Transport;

internal static class DotConnectionDiagnostics
{
    internal const string InvalidSettings = "MailTestInvalidSettings";
    internal const string CredentialReadFailed = "MailTestCredentialReadFailed";
    internal const string CredentialMissing = "MailTestCredentialMissing";
    internal const string SmtpRevocationUnavailable = "MailTestSmtpRevocationUnavailable";
    internal const string ImapRevocationUnavailable = "MailTestImapRevocationUnavailable";
    internal const string SmtpTlsFailed = "MailTestSmtpTlsFailed";
    internal const string SmtpConnectFailed = "MailTestSmtpConnectFailed";
    internal const string SmtpAuthFailed = "MailTestSmtpAuthFailed";
    internal const string ImapTlsFailed = "MailTestImapTlsFailed";
    internal const string ImapConnectFailed = "MailTestImapConnectFailed";
    internal const string ImapAuthFailed = "MailTestImapAuthFailed";
    internal const string InboxFailed = "MailTestInboxFailed";

    internal static bool IsFailureKey(string? key) => key is InvalidSettings or CredentialReadFailed or CredentialMissing or
        SmtpTlsFailed or SmtpConnectFailed or SmtpAuthFailed or ImapTlsFailed or ImapConnectFailed or ImapAuthFailed or InboxFailed or
        SmtpRevocationUnavailable or ImapRevocationUnavailable;

    internal static string ForFailure(string stage, Exception exception, bool revocationUnavailable = false)
    {
        var tls = exception is MailKit.Security.SslHandshakeException or System.Security.Authentication.AuthenticationException;
        if (exception is DotRevocationUnavailableException)
        {
            if (stage == SmtpAuthFailed) return SmtpRevocationUnavailable;
            if (stage == ImapAuthFailed) return ImapRevocationUnavailable;
        }
        return (stage, tls, revocationUnavailable || exception is DotRevocationUnavailableException) switch
        {
            (SmtpConnectFailed, true, true) => SmtpRevocationUnavailable,
            (ImapConnectFailed, true, true) => ImapRevocationUnavailable,
            (SmtpConnectFailed, true, _) => SmtpTlsFailed,
            (ImapConnectFailed, true, _) => ImapTlsFailed,
            _ => stage
        };
    }
    internal static bool IsRevocationUnavailable(SslPolicyErrors errors, IReadOnlyList<X509ChainStatus>? statuses)
    {
        if (errors != SslPolicyErrors.RemoteCertificateChainErrors || statuses is null || statuses.Count == 0)
            return false;

        const X509ChainStatusFlags unavailable = X509ChainStatusFlags.RevocationStatusUnknown | X509ChainStatusFlags.OfflineRevocation;
        var combined = X509ChainStatusFlags.NoError;
        for (var index = 0; index < statuses.Count; index++)
            combined |= statuses[index].Status;
        return (combined & unavailable) != 0 && (combined & ~unavailable) == 0;
    }
}
