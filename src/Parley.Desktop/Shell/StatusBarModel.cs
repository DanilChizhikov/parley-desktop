using Parley.Desktop.Chat;

namespace Parley.Desktop.Shell;

internal sealed record StatusBarModel(ProjectStatus Status, string StatusText)
{
    internal string? Account { get; init; }
    internal Workspace.BackendKind Provider { get; init; }
    internal string? Location { get; init; }
    internal string? Tokens { get; init; }
    internal string? Context { get; init; }
    internal bool ContextWarning { get; init; }
    internal string? Details { get; init; }
    internal IReadOnlyList<ProviderLimitSummary> Limits { get; init; } = [];
}
