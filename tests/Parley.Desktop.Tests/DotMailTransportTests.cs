using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Net.Sockets;
using System.Reflection;
using MailKit;
using MailKit.Search;
using System.Text;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MimeKit;
using Parley.Core;
using Parley.Desktop.PersonalDot;
using Parley.Desktop.PersonalDot.Transport;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class DotMailTransportTests
{
    [TestMethod]
    public void CredentialReferenceIsBoundToMailboxAndTlsEndpoints()
    {
        var original = Settings();
        Assert.IsTrue(DotMailIdentity.IsValid(original));
        Assert.IsFalse(DotMailIdentity.IsValid(original with { SmtpHost = "other.example.test" }));
        Assert.IsFalse(DotMailIdentity.IsValid(original with { ImapPort = 143 }));
        Assert.IsFalse(DotMailIdentity.IsValid(original with { UserName = "other@example.test" }));
        Assert.IsFalse(DotMailIdentity.IsValid(original with { SmtpPort = 25 }));
        Assert.IsFalse(DotMailIdentity.IsValid(original with { Sender = "Display <user@example.test>" }));
        Assert.AreNotEqual(original.CredentialReference, MailKitDotMailTransport.CredentialReference(original with { SmtpPort = 587 }));
        Assert.AreEqual(SecureSocketOptions.SslOnConnect, DotMailIdentity.SmtpSecurity(465));
        Assert.AreEqual(SecureSocketOptions.StartTls, DotMailIdentity.SmtpSecurity(587));
        Assert.AreEqual(SecureSocketOptions.SslOnConnect, DotMailIdentity.ImapSecurity(993));
        Assert.AreEqual(SecureSocketOptions.StartTls, DotMailIdentity.ImapSecurity(143));
    }

    [TestMethod]
    public async Task InvalidCredentialReferenceDoesNotAccessSecretOrNetwork()
    {
        var secrets = new CountingSecrets();
        var transport = new MailKitDotMailTransport(secrets);
        var settings = Settings() with { CredentialReference = "other-service/key" };
        var result = await transport.TestAsync(settings, CancellationToken.None);
        Assert.IsFalse(result.Connected);
        Assert.AreEqual(DotConnectionDiagnostics.InvalidSettings, result.Detail);
        Assert.AreEqual(0, secrets.Reads);
        var mail = Outgoing() with { Settings = settings };
        var send = await transport.SendAsync(mail, CancellationToken.None);
        Assert.AreEqual(DotDeliveryStatus.Rejected, send.Status);
        Assert.AreEqual(0, secrets.Reads);
        var poll = await transport.PollAsync(new DotPollRequest(settings, "1:10"), CancellationToken.None);
        Assert.IsNull(poll.Cursor);
        Assert.AreEqual(0, secrets.Reads);
        var reconcile = await transport.ReconcileAsync(new DotReconcileRequest(settings, mail.MessageId), CancellationToken.None);
        Assert.AreEqual(DotDeliveryStatus.Uncertain, reconcile.Status);
        Assert.AreEqual(0, secrets.Reads);
    }

    [TestMethod]
    public async Task ConnectionDiagnosticsDistinguishMissingAndUnreadableCredentialsWithoutNetwork()
    {
        var secrets = new CountingSecrets();
        var transport = new MailKitDotMailTransport(secrets);
        var settings = Settings();
        var missing = await transport.TestAsync(settings, CancellationToken.None);
        Assert.IsFalse(missing.Connected);
        Assert.AreEqual(DotConnectionDiagnostics.CredentialMissing, missing.Detail);
        Assert.AreEqual(1, secrets.Reads);

        secrets.ReadFailure = new UnauthorizedAccessException("Synthetic private diagnostic that must not be returned.");
        var failed = await transport.TestAsync(settings, CancellationToken.None);
        Assert.IsFalse(failed.Connected);
        Assert.AreEqual(DotConnectionDiagnostics.CredentialReadFailed, failed.Detail);
        Assert.IsTrue(DotConnectionDiagnostics.IsFailureKey(failed.Detail));
        Assert.IsFalse(DotConnectionDiagnostics.IsFailureKey(secrets.ReadFailure.Message));
        Assert.AreEqual(2, secrets.Reads);
    }

    [TestMethod]
    public void ConnectionDiagnosticsReportTlsAndAuthenticationAtTheExactStageWithoutRawErrors()
    {
        var tls = new System.Security.Authentication.AuthenticationException("Synthetic private TLS detail.");
        Assert.AreEqual(DotConnectionDiagnostics.SmtpTlsFailed,
            DotConnectionDiagnostics.ForFailure(DotConnectionDiagnostics.SmtpConnectFailed, tls));
        Assert.AreEqual(DotConnectionDiagnostics.ImapTlsFailed,
            DotConnectionDiagnostics.ForFailure(DotConnectionDiagnostics.ImapConnectFailed, tls));
        Assert.AreEqual(DotConnectionDiagnostics.SmtpAuthFailed,
            DotConnectionDiagnostics.ForFailure(DotConnectionDiagnostics.SmtpAuthFailed, tls));
        Assert.AreEqual(DotConnectionDiagnostics.ImapAuthFailed,
            DotConnectionDiagnostics.ForFailure(DotConnectionDiagnostics.ImapAuthFailed, tls));
        Assert.AreEqual(DotConnectionDiagnostics.InboxFailed,
            DotConnectionDiagnostics.ForFailure(DotConnectionDiagnostics.InboxFailed, tls));
        Assert.IsFalse(DotConnectionDiagnostics.IsFailureKey(tls.Message));
    }

    [TestMethod]
    public void RevocationUnavailableIsDiagnosedOnlyWhenNoOtherCertificateErrorExists()
    {
        var chainErrors = SslPolicyErrors.RemoteCertificateChainErrors;
        var unavailable = new X509ChainStatus { Status = X509ChainStatusFlags.RevocationStatusUnknown | X509ChainStatusFlags.OfflineRevocation };
        var revoked = new X509ChainStatus { Status = X509ChainStatusFlags.Revoked };
        var expired = new X509ChainStatus { Status = X509ChainStatusFlags.NotTimeValid };
        Assert.IsTrue(DotConnectionDiagnostics.IsRevocationUnavailable(chainErrors, [unavailable]));
        Assert.IsFalse(DotConnectionDiagnostics.IsRevocationUnavailable(chainErrors | SslPolicyErrors.RemoteCertificateNameMismatch, [unavailable]));
        Assert.IsFalse(DotConnectionDiagnostics.IsRevocationUnavailable(chainErrors, [unavailable, revoked]));
        Assert.IsFalse(DotConnectionDiagnostics.IsRevocationUnavailable(chainErrors, [unavailable, expired]));
        Assert.IsFalse(DotConnectionDiagnostics.IsRevocationUnavailable(SslPolicyErrors.None, [unavailable]));
        Assert.IsFalse(DotConnectionDiagnostics.IsRevocationUnavailable(chainErrors, []));
        var exception = new System.Security.Authentication.AuthenticationException("Synthetic private certificate detail.");
        Assert.AreEqual(DotConnectionDiagnostics.SmtpRevocationUnavailable, DotConnectionDiagnostics.ForFailure(DotConnectionDiagnostics.SmtpConnectFailed, exception, true));
        Assert.AreEqual(DotConnectionDiagnostics.ImapRevocationUnavailable, DotConnectionDiagnostics.ForFailure(DotConnectionDiagnostics.ImapConnectFailed, exception, true));
        Assert.AreEqual(DotConnectionDiagnostics.SmtpAuthFailed, DotConnectionDiagnostics.ForFailure(DotConnectionDiagnostics.SmtpAuthFailed, exception, true));
    }

    [TestMethod]
    public async Task MimeRoundTripPreservesExactAddressesAndThreadIdsButNeverTrustsHeaders()
    {
        using var sent = DotMimeCodec.Create(Outgoing());
        Assert.AreEqual("user@example.test", sent.From.Mailboxes.Single().Address);
        Assert.AreEqual("dot@example.test", sent.To.Mailboxes.Single().Address);
        Assert.AreEqual("request@example.test", sent.MessageId);
        Assert.AreEqual("prior@example.test", sent.InReplyTo);
        Assert.AreEqual("prior@example.test", sent.References.Single());
        sent.Headers.Add("Authentication-Results", "mx.example.test; dkim=pass; spf=pass; dmarc=pass");
        using var wire = new MemoryStream();
        await sent.WriteToAsync(wire);
        wire.Position = 0;
        using var parsed = await MimeMessage.LoadAsync(wire);
        var received = DateTimeOffset.UtcNow;
        var inbound = DotMimeCodec.Read(parsed, received);
        Assert.IsNotNull(inbound);
        Assert.AreEqual("<request@example.test>", inbound.MessageId);
        Assert.AreEqual("<prior@example.test>", inbound.InReplyTo);
        Assert.AreEqual("<prior@example.test>", inbound.References.Single());
        Assert.AreEqual("user@example.test", inbound.From);
        Assert.AreEqual(received, inbound.ReceivedAt);
        Assert.IsFalse(inbound.Authenticated);
        Assert.AreEqual("sample.txt", inbound.Attachments.Single().Name);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, inbound.Attachments.Single().Bytes);
    }

    [TestMethod]
    public void RejectsHeaderInjectionAndUnsafeAttachmentNames()
    {
        var mail = Outgoing();
        Assert.ThrowsExactly<ArgumentException>(() => DotMimeCodec.Create(mail with { Subject = "Hello\r\nBcc: other@example.test" }));
        Assert.ThrowsExactly<ArgumentException>(() => DotMimeCodec.Create(mail with { MessageId = "<id@example.test>\r\nX-Fake: value" }));
        Assert.ThrowsExactly<ArgumentException>(() => DotMimeCodec.Create(mail with { Attachments = [new DotAttachment { Name = "../secret.txt", Bytes = [1] }] }));
        Assert.ThrowsExactly<ArgumentException>(() => DotMimeCodec.Create(mail with { Attachments = [new DotAttachment { Name = "big.txt", Bytes = new byte[DotMimeCodec.MaximumAttachmentBytes + 1] }] }));
    }

    [TestMethod]
    public void IncomingCorrelationRejectsOverflowMalformedOrDuplicateHeaders()
    {
        using var message = DotMimeCodec.Create(Outgoing());
        message.References.Clear();
        for (var index = 0; index < 65; index++)
        {
            message.References.Add($"id{index}@example.test");
        }
        Assert.IsNull(DotMimeCodec.Read(message, DateTimeOffset.UtcNow));

        message.Headers[HeaderId.References] = "<prior@example.test> invalid";
        Assert.IsNull(DotMimeCodec.Read(message, DateTimeOffset.UtcNow));

        message.Headers[HeaderId.References] = "<prior@example.test>";
        message.Headers[HeaderId.InReplyTo] = "not-a-message-id";
        Assert.IsNull(DotMimeCodec.Read(message, DateTimeOffset.UtcNow));

        message.Headers[HeaderId.InReplyTo] = "<prior@example.test>";
        message.Headers.Add(HeaderId.InReplyTo, "<other@example.test>");
        Assert.IsNull(DotMimeCodec.Read(message, DateTimeOffset.UtcNow));
    }

    [TestMethod]
    public void IncomingPreviewRejectsIncompleteBodiesAndAttachments()
    {
        using var message = DotMimeCodec.Create(Outgoing());
        message.Body = new TextPart("plain") { Text = new string('a', DotMimeCodec.MaximumBodyLength + 1) };
        Assert.IsNull(DotMimeCodec.Read(message, DateTimeOffset.UtcNow));

        message.Body = new TextPart("html") { Text = "<p>No plain-text preview</p>" };
        Assert.IsNull(DotMimeCodec.Read(message, DateTimeOffset.UtcNow));

        var body = new BodyBuilder { TextBody = "Complete body" };
        body.Attachments.Add("oversized.bin", new byte[DotMimeCodec.MaximumAttachmentBytes + 1]);
        message.Body = body.ToMessageBody();
        Assert.IsNull(DotMimeCodec.Read(message, DateTimeOffset.UtcNow));
    }

    [TestMethod]
    public void CursorIsBoundedResumesAndResetsOnUidValidityChange()
    {
        var initial = DotMailCursor.Start(null, 29, 1000);
        Assert.AreEqual(871u, initial.LastUid);
        Assert.AreEqual(879u, initial.End(1000));
        var resumed = DotMailCursor.Start("29:879", 29, 1000);
        Assert.AreEqual(879u, resumed.LastUid);
        Assert.AreEqual(887u, resumed.End(1000));
        var reset = DotMailCursor.Start("28:999", 29, 1000);
        Assert.AreEqual(initial, reset);
        Assert.AreEqual(initial, DotMailCursor.Start("29:999999", 29, 1000));
        var complete = DotMailCursor.Start("29:999", 29, 1000);
        Assert.AreEqual(999u, complete.End(1000));
        Assert.AreEqual("29:999", complete.ToString());
        Assert.AreEqual(0u, DotMailCursor.Start(null, 29, 1).End(1));
    }

    [TestMethod]
    public async Task PollChecksSizeBeforeRequestingAnyMessageBodyOrEnvelope()
    {
        var inbox = DispatchProxy.Create<IMailFolder, OversizeMailbox>();
        var state = (OversizeMailbox)(object)inbox;
        var result = await DotMailboxReader.ReadAsync(inbox, new DotPollRequest(Settings(), "29:10"), CancellationToken.None);
        Assert.AreEqual("29:11", result.Cursor);
        Assert.IsNotNull(result.Error);
        Assert.AreEqual(0, result.Messages.Count);
        Assert.IsTrue(state.MetadataFetched);
    }

    [TestMethod]
    public async Task RequiredStartTlsRejectsSyntheticServerWithoutTlsBeforeAnyAuthentication()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = ServeNoTlsAsync(listener, deadline.Token);
        using var smtp = new SmtpClient();
        var mode = DotMailIdentity.SmtpSecurity(587);
        await Assert.ThrowsAsync<NotSupportedException>(() => smtp.ConnectAsync("127.0.0.1", port, mode, deadline.Token));
        Assert.IsFalse(smtp.IsSecure);
        smtp.Dispose();
        await server;
    }

    private static async Task ServeNoTlsAsync(TcpListener listener, CancellationToken token)
    {
        using var peer = await listener.AcceptTcpClientAsync(token);
        using var stream = peer.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var greeting = Encoding.ASCII.GetBytes("220 localhost synthetic\r\n");
        await stream.WriteAsync(greeting, token);
        var command = await reader.ReadLineAsync(token);
        Assert.IsNotNull(command);
        StringAssert.StartsWith(command, "EHLO ");
        var capabilities = Encoding.ASCII.GetBytes("250-localhost\r\n250 AUTH PLAIN\r\n");
        await stream.WriteAsync(capabilities, token);
        var following = await reader.ReadLineAsync(token);
        Assert.IsTrue(following is null || following == "QUIT");
    }

    private static DotConnectionSettings Settings()
    {
        var settings = new DotConnectionSettings
        {
            Sender = "user@example.test", UserName = "user@example.test", Recipient = "dot@example.test",
            SmtpHost = "smtp.example.test", ImapHost = "imap.example.test", Enabled = true
        };
        return settings with { CredentialReference = MailKitDotMailTransport.CredentialReference(settings) };
    }

    private static DotOutgoingMail Outgoing() => new()
    {
        Settings = Settings(), ConversationId = Guid.NewGuid(), RequestId = Guid.NewGuid(),
        MessageId = "<request@example.test>", InReplyTo = "<prior@example.test>", References = ["<prior@example.test>"],
        Subject = "Synthetic request", Body = "No real mail", Attachments = [new DotAttachment { Name = "sample.txt", ContentType = "text/plain", Bytes = [1, 2, 3] }]
    };

    public class OversizeMailbox : DispatchProxy
    {
        public bool MetadataFetched { get; private set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case "OpenAsync":
                    Assert.AreEqual(FolderAccess.ReadOnly, args![0]);
                    return Task.FromResult(FolderAccess.ReadOnly);
                case "get_UidValidity":
                    return 29u;
                case "get_UidNext":
                    return new UniqueId(29, 12);
                case "SearchAsync":
                    Assert.AreEqual(SearchTerm.And, ((SearchQuery)args![0]!).Term);
                    return Task.FromResult<IList<UniqueId>>([new UniqueId(29, 11), new UniqueId(29, 99)]);
                case "FetchAsync":
                    var requested = (IList<UniqueId>)args![0]!;
                    CollectionAssert.AreEqual(new[] { new UniqueId(29, 11) }, requested.ToArray());
                    var fetch = (IFetchRequest)args[1]!;
                    Assert.AreEqual(MessageSummaryItems.UniqueId | MessageSummaryItems.Size | MessageSummaryItems.InternalDate, fetch.Items);
                    MetadataFetched = true;
                    var oversized = new MessageSummary(0)
                    {
                        UniqueId = new UniqueId(29, 11), Size = DotMimeCodec.MaximumMessageBytes + 1u
                    };
                    return Task.FromResult<IList<IMessageSummary>>([oversized]);
                default:
                    throw new InvalidOperationException("Unexpected mailbox call: " + targetMethod?.Name);
            }
        }
    }

    private sealed class CountingSecrets : ISecretStore
    {
        public int Reads { get; private set; }
        public Exception? ReadFailure { get; set; }

        public ValueTask<string?> GetAsync(string key, CancellationToken cancellationToken)
        {
            Reads++;
            if (ReadFailure is { } failure)
                return ValueTask.FromException<string?>(failure);
            return ValueTask.FromResult<string?>(null);
        }

        public ValueTask SetAsync(string key, string value, CancellationToken cancellationToken) => throw new InvalidOperationException();
        public ValueTask DeleteAsync(string key, CancellationToken cancellationToken) => throw new InvalidOperationException();
    }
}
