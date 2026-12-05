using Parley.Core;

namespace Parley.Desktop.Workspace;

internal sealed record SavedSession(Guid Id, BackendProfile Profile, DateTimeOffset CreatedAt)
{
    public PermissionMode Mode { get; init; } = PermissionMode.Manual;
    public AutoMergeMode AutoMerge { get; init; }
}
