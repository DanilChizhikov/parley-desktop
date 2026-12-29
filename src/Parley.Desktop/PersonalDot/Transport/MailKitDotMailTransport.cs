using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MimeKit;
using Parley.Core;

namespace Parley.Desktop.PersonalDot.Transport;

internal sealed class MailKitDotMailTransport(ISecretStore secrets) : IDotMailTransport
{
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(45);

    public async Task<DotConnectionResult> TestAsync(DotConnectionSettings settings, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var deadline = Deadline(token);
        try
        {
            using var smtp = new SmtpClient();
            await ConnectAsync(smtp, settings, deadline.Token).ConfigureAwait(false);
            using var imap = new ImapClient();
            await ConnectAsync(imap, settings, deadline.Token).ConfigureAwait(false);
            await imap.Inbox.OpenAsync(FolderAccess.ReadOnly, deadline.Token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return new DotConnectionResult(true, "SMTP and IMAP are authenticated over TLS. No mail was sent.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsTransportFailure(exception))
        {
            token.ThrowIfCancellationRequested();
            return new DotConnectionResult(false, "Could not verify the mailbox connection. Check TLS endpoints and credentials.");
        }
    }

    public async Task<DotSendResult> SendAsync(DotOutgoingMail mail, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var deadline = Deadline(token);
        var submitted = false;
        try
        {
            if (!mail.Settings.Enabled)
            {
                return new DotSendResult(DotDeliveryStatus.Rejected, "The mailbox is disabled.");
            }

            using var message = DotMimeCodec.Create(mail);
            using var smtp = new SmtpClient();
            await ConnectAsync(smtp, mail.Settings, deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
            submitted = true;
            await smtp.SendAsync(message, deadline.Token).ConfigureAwait(false);
            return new DotSendResult(DotDeliveryStatus.Accepted, "Accepted by your SMTP server; delivery to Dot is not confirmed.");
        }
        catch (SmtpCommandException exception) when (submitted && IsExplicitRejection(exception))
        {
            return new DotSendResult(DotDeliveryStatus.Rejected, "The SMTP server explicitly rejected the message.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !submitted)
        {
            throw;
        }
        catch (Exception exception) when (IsTransportFailure(exception))
        {
            return submitted
                ? new DotSendResult(DotDeliveryStatus.Uncertain, "SMTP submission ended without a confirmed result. Do not resend automatically.")
                : new DotSendResult(DotDeliveryStatus.Rejected, "Unable to submit the message. Check TLS endpoints and credentials.");
        }
    }

    public async Task<DotPollResult> PollAsync(DotPollRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var deadline = Deadline(token);
        try
        {
            if (!request.Settings.Enabled)
            {
                return new DotPollResult { Error = "The mailbox is disabled." };
            }

            using var imap = new ImapClient();
            await ConnectAsync(imap, request.Settings, deadline.Token).ConfigureAwait(false);
            var result = await DotMailboxReader.ReadAsync(imap.Inbox, request, deadline.Token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsTransportFailure(exception))
        {
            token.ThrowIfCancellationRequested();
            return new DotPollResult { Error = "Could not read your mailbox over TLS. No polling cursor was advanced." };
        }
    }

    public Task<DotSendResult> ReconcileAsync(DotReconcileRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(new DotSendResult(DotDeliveryStatus.Uncertain,
            "A mailbox copy or missing reply cannot prove SMTP acceptance. Check the original request before manually resending."));
    }

    internal static string CredentialReference(DotConnectionSettings settings) => DotMailIdentity.CredentialReference(settings);

    internal static bool IsExplicitRejection(SmtpCommandException exception) =>
        (exception.ErrorCode is SmtpErrorCode.SenderNotAccepted or SmtpErrorCode.RecipientNotAccepted or SmtpErrorCode.MessageNotAccepted) &&
        (int)exception.StatusCode is >= 400 and <= 599;

    private async Task<string> PasswordAsync(DotConnectionSettings settings, CancellationToken token)
    {
        if (!DotMailIdentity.IsValid(settings))
        {
            throw new ArgumentException("Invalid mailbox settings or credential reference.");
        }

        var password = await secrets.GetAsync(settings.CredentialReference, token).ConfigureAwait(false);
        if (string.IsNullOrEmpty(password))
        {
            throw new InvalidOperationException("A mailbox credential has not been configured.");
        }

        return password;
    }

    private async Task ConnectAsync(IMailService client, DotConnectionSettings settings, CancellationToken token)
    {
        var password = await PasswordAsync(settings, token).ConfigureAwait(false);
        var smtp = client is SmtpClient;
        var host = smtp ? settings.SmtpHost.Trim() : settings.ImapHost.Trim();
        var port = smtp ? settings.SmtpPort : settings.ImapPort;
        var security = smtp ? DotMailIdentity.SmtpSecurity(port) : DotMailIdentity.ImapSecurity(port);
        await client.ConnectAsync(host, port, security, token).ConfigureAwait(false);
        if (!client.IsSecure)
        {
            throw new InvalidOperationException("TLS was not established.");
        }

        var username = DotMailIdentity.UserName(settings);
        await client.AuthenticateAsync(username, password, token).ConfigureAwait(false);
    }

    private static CancellationTokenSource Deadline(CancellationToken token)
    {
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(OperationTimeout);
        return deadline;
    }

    private static bool IsTransportFailure(Exception exception) => exception is IOException or System.Net.Sockets.SocketException or
        MailKit.Security.AuthenticationException or MailKit.Security.SslHandshakeException or MailKit.CommandException or MailKit.ProtocolException or
        System.Security.Authentication.AuthenticationException or ArgumentException or InvalidOperationException or
        OperationCanceledException or TimeoutException or FormatException or NotSupportedException;
}
