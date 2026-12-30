using Parley.Core;

namespace Parley.Desktop.Workspace;

internal sealed record WorkspacePreferences
{
    public bool AutoMerge { get; init; }
    public bool ShowReasoning { get; init; } = true;
    public bool GroupReadAndSearch { get; init; } = true;
    public PermissionMode DefaultPermission { get; init; } = PermissionMode.Manual;
    // Legacy values are retained for interpreting older per-chat consent.
    public ChatAutoApprovalPolicy AutoApprovalPolicy { get; init; }
    public Guid AutoApprovalPolicyRevision { get; init; }
    public DesktopTheme Theme { get; init; } = DesktopTheme.System;
    public string? RoleDirectory { get; init; }
    public int MaxDelegationHops { get; init; } = 4;
    public bool OpenSignInLinks { get; init; } = true;
    public double SidePanelWidth { get; init; }
    public double AgentGraphDetailsWidth { get; init; }
    public DesktopUpdateChannel UpdateChannel { get; init; }
    public bool DownloadUpdatesAutomatically { get; init; } = true;

    internal bool AllowsAutoMerge(AutoMergeMode mode) =>
        mode == AutoMergeMode.On || mode == AutoMergeMode.None && AutoMerge;
}
