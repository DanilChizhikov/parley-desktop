using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Workspace;

internal sealed record NewWorktreeChatRequest(
    WorkspaceProject Project, WorktreeStart Worktree, BackendProfile Profile, RolePreset? Role, string Prompt);
