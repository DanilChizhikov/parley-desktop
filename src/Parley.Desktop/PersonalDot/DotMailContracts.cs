namespace Parley.Desktop.PersonalDot;

internal enum DotDeliveryStatus { Queued, Sending, Accepted, Rejected, Uncertain, ReplyReceived }
internal enum DotMessageRole { User, Dot, Progress }
internal enum DotMessageTrust { Local, Authenticated, UserAccepted }
internal enum DotReportStatus { Ack, Working, Question, Completed, Blocked, Pending, Failed }

internal sealed record DotConnectionSettings
{
    public string RelayEndpoint { get; init; } = "";
    public bool RelaySiteAuthorization { get; init; }
    public string Sender { get; init; } = "";
    public string Recipient { get; init; } = "";
    public string SmtpHost { get; init; } = "";
    public int SmtpPort { get; init; } = 465;
    public string ImapHost { get; init; } = "";
    public int ImapPort { get; init; } = 993;
    public string CredentialReference { get; init; } = "";
    public string UserName { get; init; } = "";
    public bool Enabled { get; init; }
}

internal sealed record DotAttachment
{
    public string Name { get; init; } = "";
    public string ContentType { get; init; } = "application/octet-stream";
    public byte[] Bytes { get; init; } = [];
}

internal sealed record DotConnectionResult(bool Connected, string? Detail = null);
internal sealed record DotSendResult(DotDeliveryStatus Status, string? Detail = null);

internal sealed record DotOutgoingMail
{
    public DotConnectionSettings Settings { get; init; } = new();
    public Guid ConversationId { get; init; }
    public Guid RequestId { get; init; }
    public string MessageId { get; init; } = "";
    public string? InReplyTo { get; init; }
    public IReadOnlyList<string> References { get; init; } = [];
    public string Subject { get; init; } = "";
    public string Body { get; init; } = "";
    public IReadOnlyList<DotAttachment> Attachments { get; init; } = [];
}

internal sealed record DotIncomingMail
{
    public string MessageId { get; init; } = "";
    public string From { get; init; } = "";
    public string? InReplyTo { get; init; }
    public IReadOnlyList<string> References { get; init; } = [];
    public string Subject { get; init; } = "";
    public string Body { get; init; } = "";
    public DateTimeOffset ReceivedAt { get; init; }
    public bool Authenticated { get; init; }
    public IReadOnlyList<DotAttachment> Attachments { get; init; } = [];
}

internal sealed record DotPollRequest(DotConnectionSettings Settings, string? Cursor);
internal sealed record DotPollResult
{
    public IReadOnlyList<DotIncomingMail> Messages { get; init; } = [];
    public string? Cursor { get; init; }
    public string? Error { get; init; }
}
internal sealed record DotReconcileRequest(DotConnectionSettings Settings, string MessageId);

internal interface IDotMailTransport
{
    Task<DotConnectionResult> TestAsync(DotConnectionSettings settings, CancellationToken token);
    Task<DotSendResult> SendAsync(DotOutgoingMail mail, CancellationToken token);
    Task<DotPollResult> PollAsync(DotPollRequest request, CancellationToken token);
    Task<DotSendResult> ReconcileAsync(DotReconcileRequest request, CancellationToken token);
}
