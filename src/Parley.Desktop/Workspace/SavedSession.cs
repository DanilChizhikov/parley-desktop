using Parley.Core;

namespace Parley.Desktop.Workspace;

internal sealed record SavedSession(Guid Id, BackendProfile Profile, DateTimeOffset CreatedAt)
{
    private const int MaxTitleLength = 60;

    public PermissionMode Mode { get; init; } = PermissionMode.Manual;
    public AutoMergeMode AutoMerge { get; init; }
    public bool ChatAutoApprove { get; init; }
    public bool? ChatAutoApproveAllOrdinary { get; init; }
    public bool ChatAutoApproveMcp { get; init; }
    public Guid ChatAutoApproveRevision { get; init; }
    public string? Title { get; init; }
    public string? Draft { get; init; }
    public BackendProfile? NextProfile { get; init; }
    public PermissionMode? NextMode { get; init; }
    public Guid SelectionRevision { get; init; }
    public Guid? RuntimeId { get; init; }
    public IReadOnlyList<Guid> PreviousRuntimes { get; init; } = [];
    public string? PendingContext { get; init; }
    public bool ScopedLease { get; init; }
    public bool? DraftWorktree { get; init; }
    public string? WorktreeBranch { get; init; }
    public ChatOptions Options { get; init; } = new();
    public IReadOnlyList<QueuedAutoSkill>? PendingAutoSkills { get; init; }
    public bool LeadReadOnly { get; init; }
    public bool LeadWorker { get; init; }
    public bool LeadToolCatalog { get; init; }
    public Guid? LeadWorktreeOwner { get; init; }
    public string? LeadWorktreeBranch { get; init; }
    public Guid? ParentChat { get; init; }
    public string? Role { get; init; }
    public RolePreset? RolePreset { get; init; }
    public int DelegationDepth { get; init; }
    public string? ForkBackendSessionId { get; init; }
    public IReadOnlyList<string> AppliedDisabledServers { get; init; } = [];
    public string? AppliedMcpRevision { get; init; }
    public bool AppliedUnityDiagnostics { get; init; }
    public bool ToolsChanged { get; init; }
    public bool IsOpen { get; init; } = true;

    internal Guid ActiveRuntime => RuntimeId ?? Id;

    // The current consent covers standard provider invocations and attached
    // MCP tools. Older saved consent cannot authorize that expanded scope.
    internal bool HasCurrentAutoApprovalConsent =>
        ChatAutoApprove && ChatAutoApproveAllOrdinary == true && ChatAutoApproveMcp;

    internal bool NeedsAutoApprovalConsentUpdate => ChatAutoApprove && !HasCurrentAutoApprovalConsent;

    internal bool HasCurrentBroadAutoApproval(SavedSession expected) =>
        HasCurrentAutoApprovalConsent && expected.HasCurrentAutoApprovalConsent &&
        ChatAutoApproveRevision == expected.ChatAutoApproveRevision;

    internal bool HasCurrentMcpApprovalScope(SavedSession expected) =>
        HasCurrentAutoApprovalConsent && expected.HasCurrentAutoApprovalConsent &&
        AppliedMcpRevision is not null && AppliedMcpRevision == expected.AppliedMcpRevision &&
        AppliedDisabledServers.SequenceEqual(expected.AppliedDisabledServers, StringComparer.Ordinal) &&
        Options.DisabledServers.SequenceEqual(expected.Options.DisabledServers, StringComparer.Ordinal) &&
        Options.DisabledServers.SequenceEqual(AppliedDisabledServers, StringComparer.Ordinal);

    internal static string TitleFromPrompt(string prompt)
    {
        var title = prompt.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (title.Length <= MaxTitleLength)
        {
            return title;
        }

        var length = MaxTitleLength - 1;
        if (char.IsHighSurrogate(title[length - 1]))
        {
            length--;
        }

        return title[..length] + "…";
    }
}
