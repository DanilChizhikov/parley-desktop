namespace Parley.Desktop.PersonalDot;

internal sealed record DotWorkspaceState
{
    public int Version { get; init; } = 1;
    public DotConnectionSettings Settings { get; init; } = new();
    public bool ConnectionVerified { get; init; }
    public Guid ConnectionRevision { get; init; }
    public IReadOnlyList<DotConversation> Conversations { get; init; } = [];
    public IReadOnlyList<DotQuarantinedMail> Quarantine { get; init; } = [];
    public string? Cursor { get; init; }
    public string? PollError { get; init; }
}

internal sealed record DotConversation
{
    public Guid Id { get; init; }
    public string Title { get; init; } = "New conversation";
    public DateTimeOffset UpdatedAt { get; init; }
    public IReadOnlyList<DotMessage> Messages { get; init; } = [];
    public DotReport? LatestReport { get; init; }
    public DateTimeOffset? ReportAt { get; init; }
    public DotMessageTrust? ReportTrust { get; init; }
    public bool RelayMode { get; init; }
    public bool IsPermanent { get; init; }
    public bool RelayReadOnly { get; init; }
    public bool RelayCanArchive { get; init; }
}

internal sealed record DotMessage
{
    public Guid Id { get; init; }
    public Guid RequestId { get; init; }
    public string MessageId { get; init; } = "";
    public string MailboxIdentity { get; init; } = "";
    public DotMessageRole Role { get; init; }
    public DotMessageTrust Trust { get; init; }
    public string Text { get; init; } = "";
    public DateTimeOffset At { get; init; }
    public DotDeliveryStatus? Delivery { get; init; }
    public bool UncertaintyAbandoned { get; init; }
    public string Subject { get; init; } = "";
    public string ContextLabel { get; init; } = "Message only";
    public string ContextText { get; init; } = "";
    public IReadOnlyList<DotAttachment> Attachments { get; init; } = [];
    public string? InReplyTo { get; init; }
    public IReadOnlyList<string> References { get; init; } = [];
    public string? DeliveryDetail { get; init; }
}

internal sealed record DotQuarantinedMail
{
    public string MessageId { get; init; } = "";
    public string MailboxIdentity { get; init; } = "";
    public string From { get; init; } = "";
    public DateTimeOffset At { get; init; }
    public string Reason { get; init; } = "";
    public bool CanAccept { get; init; }
    public Guid? ConversationId { get; init; }
    public string Text { get; init; } = "";
    public string Subject { get; init; } = "";
    public DotIncomingMail? Candidate { get; init; }
}

internal sealed record DotAcceptReplyRequest(string MessageId, string MailboxIdentity);

internal sealed record DotRenameRequest(Guid ConversationId, string Title);
internal sealed record DotSendRequest
{
    public Guid ConversationId { get; init; }
    public Guid RequestId { get; init; }
    public string ExpectedSettingsIdentity { get; init; } = "";
    public string Text { get; init; } = "";
    public string ContextLabel { get; init; } = "Message only";
    public string ContextText { get; init; } = "";
    public IReadOnlyList<DotAttachment> Attachments { get; init; } = [];
}

internal sealed record DotReport
{
    public int Version { get; init; } = 1;
    public Guid RequestId { get; init; }
    public DotReportStatus Status { get; init; }
    public string Summary { get; init; } = "";
    public IReadOnlyList<DotTaskReport> Tasks { get; init; } = [];
    public string? Question { get; init; }
    public Guid? EvidenceId { get; init; }
    public string? RootLabel { get; init; }
    public string? RootState { get; init; }
}

internal sealed record DotTaskReport
{
    public string TaskId { get; init; } = "";
    public string Title { get; init; } = "";
    public string Agent { get; init; } = "";
    public string? Model { get; init; }
    public string State { get; init; } = "";
    public IReadOnlyList<string> DependsOn { get; init; } = [];
    public string? Notes { get; init; }
    public string? ReportedParent { get; init; }
}
