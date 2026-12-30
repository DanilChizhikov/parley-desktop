using Parley.Core;

namespace Parley.Desktop.Workspace;

internal sealed record SavedSession(Guid Id, BackendProfile Profile, DateTimeOffset CreatedAt)
{
    private const int MaxTitleLength = 60;

    public PermissionMode Mode { get; init; } = PermissionMode.Manual;
    public AutoMergeMode AutoMerge { get; init; }
    public bool ChatAutoApprove { get; init; }
    public bool? ChatAutoApproveAllOrdinary { get; init; }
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

    // A missing scope is a legacy opt-in. It was only broad if the user
    // explicitly enabled the former workspace-wide policy.
    internal bool HasBroadAutoApproval(ChatAutoApprovalPolicy? legacyPolicy) =>
        ChatAutoApprove && (ChatAutoApproveAllOrdinary ?? (legacyPolicy == ChatAutoApprovalPolicy.AllowAllOrdinary));

    internal bool HasCurrentBroadAutoApproval(SavedSession expected, WorkspacePreferences preferences,
        (ChatAutoApprovalPolicy Policy, Guid Revision)? legacyPolicy) =>
        HasBroadAutoApproval(preferences.AutoApprovalPolicy) &&
        ChatAutoApproveRevision == expected.ChatAutoApproveRevision &&
        ChatAutoApproveAllOrdinary == expected.ChatAutoApproveAllOrdinary &&
        (ChatAutoApproveAllOrdinary == true ||
         legacyPolicy is { } chosen && preferences.AutoApprovalPolicy == chosen.Policy &&
         preferences.AutoApprovalPolicyRevision == chosen.Revision);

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
