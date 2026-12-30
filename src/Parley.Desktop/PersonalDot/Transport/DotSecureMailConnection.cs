using System.Net.Security;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;

namespace Parley.Desktop.PersonalDot.Transport;

internal static class DotSecureMailConnection
{
    internal static async Task<DotRevocationProof?> ConnectAsync(IMailService client, DotConnectionSettings settings, CancellationToken token)
    {
        var smtp = client is SmtpClient;
        var host = smtp ? settings.SmtpHost.Trim() : settings.ImapHost.Trim();
        var port = smtp ? settings.SmtpPort : settings.ImapPort;
        var security = smtp ? DotMailIdentity.SmtpSecurity(port) : DotMailIdentity.ImapSecurity(port);
        DotValidatedChain? captured = null;
        var unknown = false;
        DotRevocationProof? proof = null;
        client.CheckCertificateRevocation = true;
        client.ServerCertificateValidationCallback = (_, certificate, chain, errors) =>
        {
            DotGoogleRevocationProofs.ObservePlatformRevocation(host, certificate, chain);
            unknown = DotConnectionDiagnostics.IsRevocationUnavailable(errors, chain?.ChainStatus);
            captured = unknown && OperatingSystem.IsMacOS() ? DotValidatedChain.Capture(host, certificate, chain, errors) : null;
            return errors == SslPolicyErrors.None;
        };
        try
        {
            await client.ConnectAsync(host, port, security, token).ConfigureAwait(false);
        }
        catch (SslHandshakeException) when (unknown)
        {
            token.ThrowIfCancellationRequested();
            if (captured is null || client.IsConnected)
                throw new DotRevocationUnavailableException();
            try
            {
                proof = await DotGoogleRevocationProofs.GetAsync(captured, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                token.ThrowIfCancellationRequested();
                throw new DotRevocationUnavailableException();
            }
            if (proof is null || !DotGoogleRevocationProofs.IsAllowed(proof))
                throw new DotRevocationUnavailableException();
            client.ServerCertificateValidationCallback = (_, certificate, chain, errors) =>
            {
                DotGoogleRevocationProofs.ObservePlatformRevocation(host, certificate, chain);
                return DotGoogleRevocationProofs.Admit(proof, certificate, chain, errors);
            };
            await client.ConnectAsync(host, port, security, token).ConfigureAwait(false);
            if (!DotGoogleRevocationProofs.IsAllowed(proof))
                throw new DotRevocationUnavailableException();
        }
        if (!client.IsSecure)
            throw new System.Security.Authentication.AuthenticationException("TLS was not established.");
        return proof;
    }

    internal static Task AuthenticateAsync(IMailService client, DotRevocationProof? proof,
        System.Net.NetworkCredential credential, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Task Invoke() => client.AuthenticateAsync(credential.UserName, credential.Password, token);
        return proof is null ? Invoke() : DotGoogleRevocationProofs.StartAuthentication(proof, Invoke, token);
    }
}
