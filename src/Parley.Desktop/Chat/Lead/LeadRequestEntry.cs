using Parley.Core;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat.Lead;

internal sealed record LeadRequestEntry(Guid Id, string Prompt)
{
    public bool Planning { get; init; } = true;
    public string? Error { get; init; }
    public bool NativeTurn { get; init; }
    public bool Direct { get; init; }
    public PermissionMode Mode { get; init; } = PermissionMode.Manual;
    public BackendProfile? Supervisor { get; init; }
}
